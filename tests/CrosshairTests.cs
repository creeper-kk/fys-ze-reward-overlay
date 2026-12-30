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
        VerifyCodes(check);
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
            if (shape is CrosshairShape.Quad or CrosshairShape.Square)
                style = style with { Gap = 6, Cs2 = new(1080, false, 255, 255, 58u << 21, 90) };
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

    // Classic dynamic, follow recoil on, spread 255, T, center dot, negative gap and half outline.
    private const string Dynamic = "CSDDNRM6Fx6uWSeQMREW4P8vQuj8UwKuOsyHEsdw6ifykW";
    private const string Static = "CSOEpXZyDiwUcU3tV9ax74NOAyWWTeTNFoMJmcvmXYuxcS";

    private static void VerifyCodes(Action<bool, string> check)
    {
        CrosshairAppearance Decode(string code) => CrosshairCode.Import(code, 1080) ?? throw new Exception("Rejected " + code);
        string Encode(CrosshairAppearance style) => CrosshairCode.Export(style, 1080);
        var sample = Decode(" CSyAqUtN69wWNvDFi89hfa9qHCnj5JURoPsvD99oC8V6wL\r\n");
        check(sample is { Shape: CrosshairShape.Cross, Gap: 3, Thickness: 3, Size: 8, Color: "#00FF87", Outline: false }
            && sample.ForScreen(1440) is { Gap: 4, Thickness: 4, Size: 11 }
            && Encode(sample) == "CSqqVrCAEDYvroG3i6JWWFMDsLGEGYmhc5ysQfvBujRC7L",
            "game code retains reference pixels across resolutions and exports with zero spread");
        var dynamic = Decode(Dynamic);
        check(dynamic is { Shape: CrosshairShape.CrossDot, TShape: true, Gap: -2, Thickness: 3, Size: 8,
            HalfOutline: true, Color: "#112233", OutlineColor: "#445566", Opacity: 53, OutlineOpacity: 60 }
            && Encode(dynamic) == Static && Encode(Decode(Static)) == Static,
            "static export clears recoil and spread while retaining exact RGBA, signed gap, split and scope settings");
        var quad = Decode("CSsNwa7oeYoRNiRWDNFuWkKojpTuqO7f4KyCsaUxonMtqD");
        check(quad is { Shape: CrosshairShape.Quad, Gap: 14, HalfOutline: true }
            && Encode(quad) == "CSXvibu6kp6QmLwOrJayX9q7tonT8sWQeeZ8mVdotyXdyk"
            && Decode("CSYqRyXsTcYsZjiddA6PcDs2E3fx9zfoAy2O7DjiR2ffSa").Shape == CrosshairShape.Quad
            && Decode("CSp7nWjJdN27tYOC6JvLsos3SbkwJVeFmp5aNeEQCGA5aZ").Shape == CrosshairShape.Ring,
            "quadrant and circle retain their shape when converted to static");
        check(Encode(new() { OffsetX = 8, OffsetY = -9 }) == "CSEiOHfxKA68mjeMUqOLifMCK6ipCCnJvtvnMD5Y4bDVWM"
            && Decode(Encode(new() { Shape = CrosshairShape.Dot, Size = 9 })) is { Shape: CrosshairShape.Dot, Thickness: 9 }
            && Decode(Encode(new() { Shape = CrosshairShape.Ring, Size = 7 })) is { Shape: CrosshairShape.Ring, Gap: 6, Thickness: 3 },
            "local cross, dot and ring export in CS2 units without position calibration");
        const string zeroSum = "CSiQTE4aNfORKBw5EMkufBABTjk6AKABay4VbpbOPVMCAA";
        check(Encode(Decode(zeroSum)) == zeroSum, "preserve a leading zero checksum");
        check(Decode("CSGO-7ANjy-XxRae-25YoE-7Bfnp-QQSFE") is { Shape: CrosshairShape.Cross, Gap: 2, Size: 4,
                Thickness: 1, Color: "#00FF00", Outline: false }
            && Decode("CSGO-uVqdV-kiMzk-Wyj32-EVoYP-eUs7C") is { Shape: CrosshairShape.CrossDot, Thickness: 3, Outline: true }
            && Decode("CSGO-pSHZ7-rKjA9-ozP3T-2Sjx3-CLTVP") is { Shape: CrosshairShape.Square, HalfOutline: true },
            "convert legacy v1, v3 and v4 codes to static pixel shapes");
        string[] invalid = ["", Static[..^1], Static + "A", "CSA" + Static[3..], "CS0" + Static[3..],
            "CS" + new string('9', 44), "CSGO-GADqf-jjyJ8-cSP2r-smZRo-TO2xK", "CSGO-7ANjy-XxRae-25YoE-7Bfnp-QQSFA",
            "CSDGUe2Bb4efdWRf3nn9oASUCi2dNqwuSFMLVh5ZrH8vre", "CSka8MziCyRCwWrHxpekbuAUPFvSDCnJvtvnMD5Y4bDVWM",
            "CS4BYpj7XCCuZfQ9f74F7CZKoVB2uHYttV2GPqsaPRKure"];
        check(invalid.All(code => CrosshairCode.Import(code, 1080) == null),
            "reject malformed, mismatched, overflow, match, reserved and unsupported codes");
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
        y.Value = 4;
        var code = controls.OfType<TextBox>().Single(b => AutomationProperties.GetLabeledBy(b) is TextBlock { Text: "CS2 准心代码" });
        string? clipboard = null;
        editor.CopyCrosshairCode = text => clipboard = text;
        code.Text = Dynamic;
        Click("导入");
        var draft = editor.CrosshairDraft;
        check(live == draft && draft is { OffsetX: 8, OffsetY: 4, Gap: -2, HalfOutline: true } &&
            settings.Crosshair.Shape == CrosshairShape.Dot, "import previews without saving or changing calibration");
        code.Text = "bad";
        Click("导入");
        check(editor.CrosshairDraft == draft && live == draft, "bad import leaves preview unchanged");
        Click("导出并复制");
        check(clipboard == Static && code.Text == Static, "copy the static code from the unsaved draft");
        var color = controls.OfType<TextBox>().Single(b => AutomationProperties.GetName(b) == "主体颜色十六进制值");
        color.Text = "#ABCDEF";
        check(code.Text.Length == 0, "editing clears the obsolete exported code");
        editor.CopyCrosshairCode = _ => throw new System.Runtime.InteropServices.ExternalException();
        Click("导出并复制");
        check(CrosshairCode.Import(code.Text, 1080)?.Color == "#ABCDEF" && code.SelectedText == code.Text,
            "clipboard failure leaves the edited code selected for manual copy");
        Click("保存设置");
        check(settings.Crosshair == live && settings.Crosshair.Cs2 != null, "save imported appearance and calibration");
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
