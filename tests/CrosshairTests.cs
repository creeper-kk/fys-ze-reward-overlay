using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FysZeRewardOverlay;

internal static class CrosshairTests
{
    internal static void Run(Action<bool, string> check)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { Verify(check); }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception("Crosshair rendering failed", failure);
    }

    private static void Verify(Action<bool, string> check)
    {
        (string Ratio, (int Width, int Height)[] Modes)[] groups =
        [
            ("16:10", [(1280, 800), (1440, 900), (1680, 1050), (1920, 1200), (2560, 1600), (3840, 2400)]),
            ("4:3", [(800, 600), (1024, 768), (1152, 864), (1280, 960), (1400, 1050), (1440, 1080),
                (1600, 1200), (1920, 1440), (2048, 1536)]),
            ("21:9 / ultrawide", [(1680, 720), (2520, 1080), (3360, 1440), (2560, 1080), (3440, 1440),
                (3840, 1600), (5120, 2160)])
        ];
        double[] scales = [1, 1.1, 1.25, 1.5, 1.75, 2, 2.25, 2.5, 3];
        (int Width, int Height)[] resolutions =
        [
            .. groups.SelectMany(g => g.Modes),
            (1280, 720), (1280, 1024), (1366, 768), (1600, 900), (1920, 1080), (2560, 1440), (3840, 2160),
            (5120, 1440), (1080, 1920), (1919, 1080), (1920, 1079), (1919, 1079)
        ];
        int cases = 0;
        foreach (double scale in scales)
        foreach (var (width, height) in resolutions)
        foreach (var (left, top) in new[] { (0, 0), (-width, -240), (2560, -height) })
        foreach (var (dx, dy) in new[] { (0, 0), (-7, 5), (64, -64) })
        {
            var bounds = new System.Drawing.Rectangle(left, top, width, height);
            var style = new CrosshairAppearance { OffsetX = dx, OffsetY = dy };
            int pixels = (int)Math.Round(112 * scale);
            var p = CrosshairPlacement.Calculate(bounds, pixels, pixels, style);
            if (p.Left + p.CenterPixels.X != left + width / 2d + dx ||
                p.Top + p.CenterPixels.Y != top + height / 2d + dy)
                throw new Exception($"Misplaced {bounds}, scale {scale}, offset {dx},{dy}");
            cases++;
        }
        check(cases > 0, $"{cases} placements across {resolutions.Length} resolutions, {scales.Length} scales, 3 origins and 3 calibrations");

        foreach (var (ratio, modes) in groups)
        {
            double maxError = 0;
            foreach (var (width, height) in modes)
            foreach (double scale in scales)
            {
                var bounds = new System.Drawing.Rectangle(0, 0, width, height);
                var view = new CrosshairView();
                VisualTreeHelper.SetRootDpi(view, new DpiScale(scale, scale));
                var dot = new CrosshairAppearance { Shape = CrosshairShape.Dot, Size = 5 };
                foreach (var style in new[] { new CrosshairAppearance(), dot with { OffsetX = -7, OffsetY = 5 }, dot })
                {
                    var error = RenderError(view, bounds, scale, style);
                    maxError = Math.Max(maxError, Math.Max(Math.Abs(error.X), Math.Abs(error.Y)));
                }
            }
            check(maxError < 0.1, $"{ratio}: {modes.Length} resolutions, {modes.Length * scales.Length * 3} renders " +
                $"(default, offset, recentered), max axis error {maxError:F5} px");
        }

        int renders = 0;
        foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2, 1.1 })
        foreach (int width in new[] { 1920, 1919 })
        foreach (var shape in Enum.GetValues<CrosshairShape>())
        foreach (int thickness in new[] { 1, 2, 3 })
        {
            var style = new CrosshairAppearance { Shape = shape, Thickness = thickness, Size = thickness + 4,
                OffsetX = -5, OffsetY = 2, Outline = thickness != 1 };
            var bounds = new System.Drawing.Rectangle(-width, 100, width, 1080);
            var view = new CrosshairView();
            VisualTreeHelper.SetRootDpi(view, new DpiScale(scale, scale));
            var error = RenderError(view, bounds, scale, style);
            if (Math.Abs(error.X) > 0.1 || Math.Abs(error.Y) > 0.1)
                throw new Exception($"{shape}, thickness {thickness}, scale {scale}, width {width}: error {error}");
            renders++;
        }
        check(renders > 0, $"{renders} rendered crosshairs centered within 0.1 physical pixel");
        VerifyEditor(check);
    }

    private static Vector RenderError(CrosshairView view, System.Drawing.Rectangle bounds, double scale, CrosshairAppearance style)
    {
        int pixels = (int)Math.Round(112 * scale);
        var p = CrosshairPlacement.Calculate(bounds, pixels, pixels, style);
        view.Update(style, p.CenterPixels);
        var size = new Size(pixels / scale, pixels / scale);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();
        var target = new RenderTargetBitmap(pixels, pixels, scale * 96, scale * 96, PixelFormats.Pbgra32);
        target.Render(view);
        var data = new byte[pixels * pixels * 4];
        target.CopyPixels(data, pixels * 4, 0);
        double sum = 0, x = 0, y = 0;
        for (int i = 0; i < pixels * pixels; i++)
        {
            int alpha = data[i * 4 + 3];
            sum += alpha;
            x += alpha * (i % pixels + 0.5);
            y += alpha * (i / pixels + 0.5);
        }
        if (sum == 0) throw new Exception($"Empty crosshair at {bounds}, scale {scale}");
        return new Vector(p.Left + x / sum - (bounds.Left + bounds.Width / 2d + style.OffsetX),
            p.Top + y / sum - (bounds.Top + bounds.Height / 2d + style.OffsetY));
    }

    private static void VerifyEditor(Action<bool, string> check)
    {
        var settings = Settings.CreateDefault();
        settings.Crosshair = new() { Shape = CrosshairShape.Dot, Color = "#11AACC", Size = 7 };
        var editor = new SettingsWindow(() => settings, (next, _) => { settings = next; return null; }, () => { }, () => { });
        CrosshairAppearance? live = null;
        editor.CrosshairPreviewChanged += style => live = style;
        var root = (FrameworkElement)editor.Content;
        var page = Children(root).OfType<RadioButton>().Single(b => AutomationProperties.GetName(b) == "屏幕准心");
        page.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var size = new Size(930, 560);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        var controls = Children(root).ToList();
        var x = controls.OfType<TextBox>().Single(b => AutomationProperties.GetName(b) == "水平偏移数值");
        var y = controls.OfType<Slider>().Single(b => AutomationProperties.GetName(b) == "垂直偏移");
        void Click(string text) => controls.OfType<Button>().Single(b => Equals(b.Content, text))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        check(x.ActualWidth > 0 && y.ActualWidth > 0 && y.TranslatePoint(new Point(0, y.ActualHeight), root).Y < size.Height,
            "calibration fits the minimum settings window");
        x.Text = "-6";
        y.Value = 4;
        check(live is { OffsetX: -6, OffsetY: 4 } && settings.Crosshair.OffsetX == 0, "calibration previews without saving");
        Click("保存设置");
        check(settings.Crosshair == live, "save commits the calibrated position");
        Click("恢复居中");
        check(live == (settings.Crosshair with { OffsetX = 0, OffsetY = 0 }), "recenter keeps custom dot and color");
        editor.SelectPreviewTab(0);
        check(live == settings.Crosshair && editor.CrosshairDraft == null, "leaving the editor restores saved calibration");
        page.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        x.Text = "8";
        Click("恢复默认准心");
        check(live == new CrosshairAppearance(), "full reset restores appearance and position");
        editor.Close();

        static IEnumerable<DependencyObject> Children(DependencyObject parent)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                yield return child;
                foreach (var item in Children(child)) yield return item;
            }
        }
    }
}
