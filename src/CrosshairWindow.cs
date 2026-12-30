using System;
using System.Linq;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace FysZeRewardOverlay;

public enum CrosshairShape { Cross, CrossDot, Dot, Ring, Square, Quad }

public sealed record CrosshairAppearance
{
    internal const string DefaultColor = "#FF726F";
    internal const int MaxOffset = 64;
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public CrosshairShape Shape { get; init; } = CrosshairShape.CrossDot;
    public string Color { get; init; } = DefaultColor;
    public int Size { get; init; } = 5;
    public int Thickness { get; init; } = 2;
    public int Gap { get; init; }
    public int Opacity { get; init; } = 100;
    public bool Outline { get; init; } = true;
    public bool HalfOutline { get; init; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal Cs2Settings? Cs2 { get; init; }
    public string OutlineColor { get; init; } = "#000000";
    public int OutlineOpacity { get; init; } = 100;
    public bool TShape { get; init; }
    public int OffsetX { get; init; }
    public int OffsetY { get; init; }

    internal CrosshairAppearance Validated()
    {
        bool game = Cs2 is { IsValid: true };
        return this with
        {
            Cs2 = game ? Cs2 : null,
            Shape = Enum.IsDefined(Shape) && (game || Shape <= CrosshairShape.Ring) ? Shape : CrosshairShape.Cross,
            Color = Color is not null && OverlayTextStyle.IsValidColor(Color) ? Color.ToUpperInvariant() : DefaultColor,
            Size = game ? Math.Clamp(Size, 0, 255) : Math.Clamp(Size, 1, 30),
            Thickness = game ? Math.Clamp(Thickness, 0, 32) : Math.Clamp(Thickness, 1, 8),
            Gap = game ? Math.Clamp(Gap, -3840, 3840) : Math.Clamp(Gap, 0, 20),
            Opacity = Math.Clamp(Opacity, 0, 100),
            OutlineColor = OutlineColor is not null && OverlayTextStyle.IsValidColor(OutlineColor) ? OutlineColor.ToUpperInvariant() : "#000000",
            OutlineOpacity = Math.Clamp(OutlineOpacity, 0, 100),
            OffsetX = Math.Clamp(OffsetX, -MaxOffset, MaxOffset),
            OffsetY = Math.Clamp(OffsetY, -MaxOffset, MaxOffset)
        };
    }

    internal CrosshairAppearance ForScreen(int height)
    {
        if (Cs2 == null || Cs2.ScreenHeight == height) return this;
        int Scale(int n) => n == 0 ? 0 : Math.Sign(n) * Math.Max(1,
            (int)Math.Round(Math.Abs(n) * (double)height / Cs2.ScreenHeight, MidpointRounding.AwayFromZero));
        return this with { Size = Scale(Size), Thickness = Scale(Thickness), Gap = Scale(Gap) };
    }
}

internal readonly record struct CrosshairPlacement(int Left, int Top, Point CenterPixels)
{
    internal static CrosshairPlacement Calculate(System.Drawing.Rectangle screen, double widthPixels,
        double heightPixels, CrosshairAppearance style)
    {
        // HWND positions are integers. Keep any half pixel from an odd display dimension in the drawing.
        double x = screen.Left + screen.Width / 2d + style.OffsetX;
        double y = screen.Top + screen.Height / 2d + style.OffsetY;
        int left = (int)Math.Round(x - widthPixels / 2);
        int top = (int)Math.Round(y - heightPixels / 2);
        return new(left, top, new Point(x - left, y - top));
    }
}

internal sealed class CrosshairView : FrameworkElement
{
    private CrosshairAppearance style = new();
    private Point? centerPixels;
    internal int Zoom { get; init; } = 1;

    internal void Update(CrosshairAppearance next, Point? center = null)
    {
        style = next;
        centerPixels = center;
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
        var center = centerPixels ?? new Point(ActualWidth * dpi.DpiScaleX / 2, ActualHeight * dpi.DpiScaleY / 2);
        dc.PushTransform(new TranslateTransform(center.X / dpi.DpiScaleX, center.Y / dpi.DpiScaleY));
        dc.PushTransform(new ScaleTransform(Zoom / dpi.DpiScaleX, Zoom / dpi.DpiScaleY));
        var body = Shape(0);
        if (style.Outline && style.OutlineOpacity > 0)
        {
            var outside = Shape(style.HalfOutline ? 0.5 : 1);
            if (style.HalfOutline) outside.Transform = new TranslateTransform(-0.5, -0.5);
            var outline = new CombinedGeometry(GeometryCombineMode.Exclude, outside, body);
            Draw(outline, style.OutlineColor, style.OutlineOpacity);
        }
        Draw(body, style.Color, style.Opacity);
        dc.Pop();
        dc.Pop();

        void Draw(Geometry geometry, string color, int opacity)
        {
            var brush = OverlayWindow.Brush(color);
            brush.Opacity = opacity / 100d;
            dc.DrawGeometry(brush, null, geometry);
        }

        Geometry Shape(double border)
        {
            int size = style.Size, gap = style.Gap, thickness = style.Thickness;
            if (style.Cs2 != null) return GameShape(style, border);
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
            double width = thickness + 2 * border, length = size + 2 * border;
            double inner = gap + thickness / 2d;
            if (!style.TShape) geometry.Children.Add(new RectangleGeometry(new Rect(start, -inner - size - border, width, length)));
            geometry.Children.Add(new RectangleGeometry(new Rect(start, inner - border, width, length)));
            geometry.Children.Add(new RectangleGeometry(new Rect(-inner - size - border, start, length, width)));
            geometry.Children.Add(new RectangleGeometry(new Rect(inner - border, start, length, width)));
            return geometry;
        }
    }

    private static Geometry GameShape(CrosshairAppearance style, double border)
    {
        var parts = new GeometryGroup { FillRule = FillRule.Nonzero };
        int width = style.Thickness;
        if (width == 0) return parts;
        double half = width / 2d + border;
        if (style.Shape is CrosshairShape.Dot or CrosshairShape.CrossDot || style.Cs2!.Dot)
            parts.Children.Add(Box(half));
        if (style.Shape == CrosshairShape.Dot) return parts;

        int radius = Math.Max(0, style.Gap);
        if (style.Shape is CrosshairShape.Cross or CrosshairShape.CrossDot)
        {
            if (style.Size == 0) return parts;
            double start = radius - (width % 2) * 0.5 - border;
            double length = style.Size + 2 * border;
            if (!style.TShape) Bar(-half, -start - length, 2 * half, length);
            Bar(-half, start, 2 * half, length);
            Bar(-start - length, -half, length, 2 * half);
            Bar(start, -half, length, 2 * half);
        }
        else if (style.Shape == CrosshairShape.Square)
        {
            parts.Children.Add(new CombinedGeometry(GeometryCombineMode.Exclude,
                Box(radius + width + border), Box(Math.Max(0, radius - border))));
        }
        else
        {
            double outer = Math.Max(1, radius) + width;
            double stroke = style.Shape == CrosshairShape.Ring ? Math.Max(1, width - 1) : width;
            double ratio = style.Shape == CrosshairShape.Quad ? Math.Min(1, ((style.Cs2!.Split >> 21) & 127) / 100d) : 1;
            var ring = new CombinedGeometry(GeometryCombineMode.Exclude, Circle(outer + border),
                Circle(Math.Max(0, outer - stroke - border)));
            if (ratio == 1) parts.Children.Add(ring);
            else if (ratio > 0)
            {
                var sectors = new StreamGeometry();
                using (var ctx = sectors.Open())
                {
                    double angle = Math.PI * (1 - ratio) / 4;
                    for (int i = 0; i < 4; i++)
                    {
                        ctx.BeginFigure(new Point(), true, true);
                        ctx.LineTo(Edge(i * Math.PI / 2 + angle), true, false);
                        ctx.LineTo(Edge((i + 1) * Math.PI / 2 - angle), true, false);
                    }
                }
                parts.Children.Add(new CombinedGeometry(GeometryCombineMode.Intersect, ring, sectors));
                Point Edge(double a) => new(2 * (outer + border) * Math.Cos(a), 2 * (outer + border) * Math.Sin(a));
            }
        }
        return parts;

        static RectangleGeometry Box(double r) => new(new Rect(-r, -r, 2 * r, 2 * r));
        static EllipseGeometry Circle(double r) => new(new Point(), r, r);
        void Bar(double x, double y, double w, double h) => parts.Children.Add(new RectangleGeometry(new Rect(x, y, w, h)));
    }
}

internal sealed class CrosshairWindow : Window
{
    private readonly CrosshairView view = new();
    private CrosshairAppearance style;
    private string displayName;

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
        style = appearance;
        var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
        displayName = screen.DeviceName;
        SourceInitialized += (_, _) =>
        {
            Native.SetClickThrough(new WindowInteropHelper(this).Handle, true);
            Center(screen);
            SystemEvents.DisplaySettingsChanged += DisplayChanged;
        };
        Loaded += (_, _) => Recenter();
        view.SizeChanged += (_, _) => Recenter();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Recenter);
        Closed += (_, _) => SystemEvents.DisplaySettingsChanged -= DisplayChanged;
    }

    internal void Update(CrosshairAppearance appearance)
    {
        style = appearance;
        Recenter();
    }

    private void DisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Recenter);

    private void Recenter()
    {
        if (!IsVisible) return;
        var screen = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == displayName)
            ?? Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);
        displayName = screen.DeviceName;
        Center(screen);
    }

    private void Center(Forms.Screen screen)
    {
        var dpi = VisualTreeHelper.GetDpi(view);
        var fitted = style.ForScreen(screen.Bounds.Height);
        int radius = Math.Max(0, fitted.Gap) + Math.Max(fitted.Size, fitted.Thickness) + 2;
        Width = Math.Max(112, Math.Min(screen.Bounds.Width, radius * 2) / dpi.DpiScaleX);
        Height = Math.Max(112, Math.Min(screen.Bounds.Height, radius * 2) / dpi.DpiScaleY);
        var placement = CrosshairPlacement.Calculate(screen.Bounds,
            (view.ActualWidth > 0 ? view.ActualWidth : Width) * dpi.DpiScaleX,
            (view.ActualHeight > 0 ? view.ActualHeight : Height) * dpi.DpiScaleY, style);
        view.Update(fitted, placement.CenterPixels);
        Native.MoveWindow(new WindowInteropHelper(this).Handle, placement.Left, placement.Top);
    }
}
