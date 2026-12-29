using System;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace FysZeRewardOverlay;

public enum CrosshairShape { Cross, CrossDot, Dot, Ring }

public sealed record CrosshairAppearance
{
    internal const string DefaultColor = "#FF726F";
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public CrosshairShape Shape { get; init; } = CrosshairShape.CrossDot;
    public string Color { get; init; } = DefaultColor;
    public int Size { get; init; } = 5;
    public int Thickness { get; init; } = 2;
    public int Gap { get; init; }
    public int Opacity { get; init; } = 100;
    public bool Outline { get; init; } = true;
    public string OutlineColor { get; init; } = "#000000";
    public int OutlineOpacity { get; init; } = 100;
    public bool TShape { get; init; }

    internal CrosshairAppearance Validated() => this with
    {
        Shape = Enum.IsDefined(Shape) ? Shape : CrosshairShape.Cross,
        Color = Color is not null && OverlayTextStyle.IsValidColor(Color) ? Color.ToUpperInvariant() : DefaultColor,
        Size = Math.Clamp(Size, 1, 30),
        Thickness = Math.Clamp(Thickness, 1, 8),
        Gap = Math.Clamp(Gap, 0, 20),
        Opacity = Math.Clamp(Opacity, 0, 100),
        OutlineColor = OutlineColor is not null && OverlayTextStyle.IsValidColor(OutlineColor) ? OutlineColor.ToUpperInvariant() : "#000000",
        OutlineOpacity = Math.Clamp(OutlineOpacity, 0, 100)
    };
}

internal sealed class CrosshairView : FrameworkElement
{
    private CrosshairAppearance style = new();
    internal int Zoom { get; init; } = 1;

    internal void Update(CrosshairAppearance next)
    {
        style = next;
        InvalidateVisual();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        // Keep dimensions in physical pixels, independent of Windows display scaling.
        var dpi = VisualTreeHelper.GetDpi(this);
        dc.PushTransform(new TranslateTransform(Math.Round(ActualWidth * dpi.DpiScaleX / 2) / dpi.DpiScaleX,
            Math.Round(ActualHeight * dpi.DpiScaleY / 2) / dpi.DpiScaleY));
        dc.PushTransform(new ScaleTransform(Zoom / dpi.DpiScaleX, Zoom / dpi.DpiScaleY));
        // Odd widths share one pixel at the center, including the dot and both arms.
        double offset = (style.Shape == CrosshairShape.Dot ? style.Size : style.Thickness) % 2 / 2d;
        dc.PushTransform(new TranslateTransform(offset, offset));
        var body = Shape(0);
        if (style.Outline && style.OutlineOpacity > 0)
        {
            var outline = new CombinedGeometry(GeometryCombineMode.Exclude, Shape(1), body);
            Draw(outline, style.OutlineColor, style.OutlineOpacity);
        }
        Draw(body, style.Color, style.Opacity);
        dc.Pop();
        dc.Pop();
        dc.Pop();

        void Draw(Geometry geometry, string color, int opacity)
        {
            var brush = OverlayWindow.Brush(color);
            brush.Opacity = opacity / 100d;
            dc.DrawGeometry(brush, null, geometry);
        }

        Geometry Shape(int border)
        {
            int size = style.Size, gap = style.Gap, thickness = style.Thickness;
            if (style.Shape == CrosshairShape.Ring)
            {
                double outer = size + thickness + border, hole = size - border;
                return new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(new Point(), outer, outer),
                    new EllipseGeometry(new Point(), hole, hole));
            }
            var geometry = new GeometryGroup { FillRule = FillRule.Nonzero };
            if (style.Shape is CrosshairShape.Dot or CrosshairShape.CrossDot)
            {
                double radius = (style.Shape == CrosshairShape.Dot ? size : thickness) / 2d + border;
                if (style.Shape == CrosshairShape.CrossDot && gap == 0)
                    geometry.Children.Add(new RectangleGeometry(new Rect(-radius, -radius, radius * 2, radius * 2)));
                else geometry.Children.Add(new EllipseGeometry(new Point(), radius, radius));
                if (style.Shape == CrosshairShape.Dot) return geometry;
            }
            double start = -thickness / 2d - border;
            int width = thickness + 2 * border, length = size + 2 * border;
            double inner = gap + thickness / 2d;
            if (!style.TShape) geometry.Children.Add(new RectangleGeometry(new Rect(start, -inner - size - border, width, length)));
            geometry.Children.Add(new RectangleGeometry(new Rect(start, inner - border, width, length)));
            geometry.Children.Add(new RectangleGeometry(new Rect(-inner - size - border, start, length, width)));
            geometry.Children.Add(new RectangleGeometry(new Rect(inner - border, start, length, width)));
            return geometry;
        }
    }
}

internal sealed class CrosshairWindow : Window
{
    private readonly CrosshairView view = new();

    internal CrosshairWindow(CrosshairAppearance appearance)
    {
        Title = "ZE 屏幕准心";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Width = Height = 112;
        Content = view;
        Update(appearance);
        SourceInitialized += (_, _) =>
        {
            Native.SetClickThrough(new WindowInteropHelper(this).Handle, true);
            Center(Forms.Screen.FromPoint(Forms.Cursor.Position));
            SystemEvents.DisplaySettingsChanged += DisplayChanged;
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Recenter);
        Closed += (_, _) => SystemEvents.DisplaySettingsChanged -= DisplayChanged;
    }

    internal void Update(CrosshairAppearance appearance) => view.Update(appearance);

    private void DisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Recenter);

    private void Recenter()
    {
        if (IsVisible) Center(Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle));
    }

    private void Center(Forms.Screen screen)
    {
        var bounds = screen.Bounds;
        var dpi = VisualTreeHelper.GetDpi(this);
        Native.MoveWindow(new WindowInteropHelper(this).Handle,
            bounds.Left + bounds.Width / 2 - (int)Math.Round(Width * dpi.DpiScaleX / 2),
            bounds.Top + bounds.Height / 2 - (int)Math.Round(Height * dpi.DpiScaleY / 2));
    }
}
