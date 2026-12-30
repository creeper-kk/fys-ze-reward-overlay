using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace FysZeRewardOverlay;

public sealed partial class SettingsWindow
{
    private static readonly string[] LocalShapes = ["十字", "圆点", "空心圆"];
    private static readonly string[] GameShapes = ["十字", "点", "空心圆", "空心方框", "四段圆弧"];
    private Cs2Settings? gameSettings;
    private readonly TextBox shareCode = new();
    private readonly TextBlock codeStatus = OverlayWindow.Text("", 12, "#B9BCC4");
    private bool exportedCode;
    internal System.Action<string> CopyCrosshairCode { get; set; } = Clipboard.SetText;
    private int crosshairPageIndex;
    private readonly DockPanel crosshairPane = new() { Visibility = Visibility.Collapsed };
    private readonly CrosshairView crosshairPreview = new();
    private readonly CrosshairView crosshairDetail = new() { Zoom = 3 };
    private readonly TextBlock crosshairHint = OverlayWindow.Text("", 12, "#B9BCC4");
    private readonly ComboBox sightType = Choice(LocalShapes);
    private readonly ComboBox crosshairOutline = Choice("完整轮廓", "无轮廓", "半轮廓");
    private readonly ComboBox centerDot = Choice("是", "否");
    private readonly ComboBox tShape = Choice("是", "否");
    private readonly TextBox crosshairColor = new();
    private readonly TextBox outlineColor = new();
    private readonly Slider crosshairSize = CrosshairSlider(1, 30);
    private readonly Slider crosshairThickness = CrosshairSlider(1, 8);
    private readonly Slider crosshairGap = CrosshairSlider(0, 20);
    private readonly Slider crosshairOpacity = CrosshairSlider(0, 100);
    private readonly Slider outlineOpacity = CrosshairSlider(0, 100);
    private readonly Slider offsetX = CrosshairSlider(-CrosshairAppearance.MaxOffset, CrosshairAppearance.MaxOffset);
    private readonly Slider offsetY = CrosshairSlider(-CrosshairAppearance.MaxOffset, CrosshairAppearance.MaxOffset);
    internal event System.Action<CrosshairAppearance>? CrosshairPreviewChanged;
    internal CrosshairAppearance? CrosshairDraft =>
        crosshairPane.Visibility == Visibility.Visible ? ReadCrosshair().Validated() : null;

    private static ComboBox Choice(params string[] options) => new()
    {
        ItemsSource = options, SelectedIndex = 0, Width = 140, HorizontalAlignment = HorizontalAlignment.Right
    };

    private static Slider CrosshairSlider(int min, int max) => new()
    {
        Minimum = min, Maximum = max, TickFrequency = 1, IsSnapToTickEnabled = true,
        IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center
    };

    private void AddCrosshairPage()
    {
        crosshairPageIndex = pages.Count;
        var panel = AddPage("屏幕准心", "\uE8B0");
        crosshairHint.TextWrapping = TextWrapping.Wrap;
        crosshairHint.Margin = new Thickness(0, 0, 0, 14);
        panel.Children.Add(crosshairHint);
        AddCodeControls(panel);
        Row("准心样式", sightType);
        ColorRow("主体颜色", crosshairColor, crosshairOpacity, CrosshairAppearance.DefaultColor);
        Row("轮廓", crosshairOutline);
        var outlineRow = ColorRow("轮廓颜色", outlineColor, outlineOpacity, "#000000");
        var thickness = Row("粗细", Numeric(crosshairThickness, "粗细"));
        var dot = Row("中心点", centerDot);
        var length = Row("长度", Numeric(crosshairSize, "长度"));
        var gap = Row("间隙", Numeric(crosshairGap, "间隙"));
        var tee = Row("T 形准星", tShape);
        foreach (var choice in new[] { sightType, crosshairOutline, centerDot, tShape })
            choice.SelectionChanged += (_, _) => { EnableRows(); Changed(); };
        EnableRows();
        var reset = Button("恢复默认准心", () => LoadCrosshair(new()), false);
        reset.Margin = new Thickness(0, 14, 0, 0);
        panel.Children.Add(reset);

        void EnableRows()
        {
            bool cross = sightType.SelectedIndex == 0;
            bool game = gameSettings != null;
            Enable(outlineRow, crosshairOutline.SelectedIndex != 1);
            Enable(thickness, game || sightType.SelectedIndex != 1);
            bool hasGap = cross || game && sightType.SelectedIndex != 1;
            Enable(dot, hasGap);
            Enable(gap, hasGap);
            Enable(tee, cross);
            length.Visibility = game && !cross ? Visibility.Collapsed : Visibility.Visible;
            ((TextBlock)((Grid)thickness.Child).Children[0]).Text = game && sightType.SelectedIndex == 1 ? "直径" : "粗细";
            ((TextBlock)((Grid)length.Child).Children[0]).Text = sightType.SelectedIndex switch
            {
                1 => "直径", 2 => "内半径", _ => "长度"
            };
            static void Enable(Border row, bool enabled)
            {
                row.IsEnabled = enabled;
                row.Opacity = enabled ? 1 : 0.4;
            }
        }

        Border Row(string name, FrameworkElement control)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.6, GridUnitType.Star), MinWidth = 72 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            var label = OverlayWindow.Text(name, 13, "#E6E6EB");
            label.TextWrapping = TextWrapping.Wrap;
            grid.Children.Add(label);
            AutomationProperties.SetLabeledBy(control, label);
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            var row = new Border
            {
                Padding = new Thickness(0, 9, 0, 9), BorderThickness = new Thickness(0, 0, 0, 1),
                BorderBrush = OverlayWindow.Brush("#323235"), Child = grid
            };
            panel.Children.Add(row);
            return row;
        }

        DockPanel Numeric(Slider slider, string name, string? unit = null)
        {
            var box = new TextBox { Width = unit == "%" ? 42 : 50, TextAlignment = TextAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            StyleTextBox(box);
            box.Padding = new Thickness(3, 6, 3, 6);
            box.ToolTip = "";
            box.ToolTipOpening += (_, _) => box.ToolTip = $"{slider.Minimum} 至 {slider.Maximum} " + (unit ?? "px");
            AutomationProperties.SetName(box, name + "数值");
            AutomationProperties.SetName(slider, name);
            var line = new DockPanel();
            if (unit != null)
            {
                var suffix = OverlayWindow.Text(" " + unit, 12, "#B9BCC4");
                DockPanel.SetDock(suffix, Dock.Right);
                line.Children.Add(suffix);
            }
            DockPanel.SetDock(box, Dock.Right);
            line.Children.Add(box);
            line.Children.Add(slider);
            box.Text = slider.Value.ToString("0");
            box.GotKeyboardFocus += (_, _) => box.SelectAll();
            box.TextChanged += (_, _) =>
            {
                if (int.TryParse(box.Text, out int n) && n >= slider.Minimum && n <= slider.Maximum)
                    slider.Value = n;
            };
            box.LostKeyboardFocus += (_, _) => Commit();
            box.KeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter) { Commit(); box.SelectAll(); e.Handled = true; }
            };
            slider.ValueChanged += (_, _) =>
            {
                string text = slider.Value.ToString("0");
                if (box.Text != text) box.Text = text;
                Changed();
            };
            void Commit()
            {
                if (int.TryParse(box.Text, out int n)) slider.Value = System.Math.Clamp(n, slider.Minimum, slider.Maximum);
                box.Text = slider.Value.ToString("0");
            }
            return line;
        }

        Border ColorRow(string name, TextBox input, Slider opacity, string fallback)
        {
            StyleTextBox(input);
            input.Width = 72;
            input.Padding = new Thickness(4, 6, 4, 6);
            input.Margin = new Thickness(6, 0, 0, 0);
            AutomationProperties.SetName(input, name + "十六进制值");
            var line = Numeric(opacity, name + "不透明度", "%");
            var chip = new Border { Width = 28, Height = 20, CornerRadius = new CornerRadius(4) };
            var pick = Button("", () => PickTextColor(input, fallback), false);
            pick.Content = chip;
            pick.Margin = new Thickness(6, 0, 0, 0);
            pick.Padding = new Thickness(4);
            pick.ToolTip = "点击选色";
            AutomationProperties.SetName(pick, name + "选色");
            DockPanel.SetDock(pick, Dock.Right);
            DockPanel.SetDock(input, Dock.Right);
            line.Children.Insert(0, pick);
            line.Children.Insert(1, input);
            input.TextChanged += (_, _) =>
            {
                var hex = input.Text.Trim();
                chip.Background = OverlayWindow.Brush(OverlayTextStyle.IsValidColor(hex) ? hex : fallback);
                Changed();
            };
            opacity.ValueChanged += (_, _) => chip.Opacity = opacity.Value / 100;
            return Row(name, line);
        }

        var heading = OverlayWindow.Text("准心预览", 15, "#F0F0F2", true);
        heading.Margin = new Thickness(0, 0, 0, 13);
        DockPanel.SetDock(heading, Dock.Top);
        crosshairPane.Children.Add(heading);
        var calibration = new StackPanel();
        var header = new DockPanel();
        var recenter = Button("恢复居中", () => offsetX.Value = offsetY.Value = 0, false);
        recenter.Margin = new Thickness(0);
        recenter.ToolTip = "只清零位置偏移，保留准心样式";
        DockPanel.SetDock(recenter, Dock.Right);
        header.Children.Add(recenter);
        header.Children.Add(OverlayWindow.Text("位置校准", 15, "#F0F0F2", true));
        calibration.Children.Add(header);
        var note = OverlayWindow.Text("水平正值向右，垂直正值向下，负值反向。", 12, "#B9BCC4");
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(0, 4, 0, 2);
        calibration.Children.Add(note);
        AddAxis("水平偏移", offsetX);
        AddAxis("垂直偏移", offsetY);
        var card = new Border
        {
            Background = OverlayWindow.Brush("#202023"), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14), Margin = new Thickness(0, 12, 0, 0), Child = calibration
        };
        DockPanel.SetDock(card, Dock.Bottom);
        crosshairPane.Children.Add(card);

        void AddAxis(string name, Slider slider)
        {
            var axis = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var label = OverlayWindow.Text(name, 13, "#E6E6EB");
            label.Margin = new Thickness(0, 0, 16, 0);
            axis.Children.Add(label);
            axis.Children.Add(Numeric(slider, name, "px"));
            calibration.Children.Add(axis);
        }

        var previews = new Grid();
        previews.RowDefinitions.Add(new RowDefinition());
        previews.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.5, GridUnitType.Star) });
        crosshairPane.Children.Add(previews);
        AddSample(0, "实际大小", "#202023", "#B9BCC4", crosshairPreview);
        AddSample(1, "放大 3 倍", "#CFD6DD", "#414B55", crosshairDetail);

        void AddSample(int row, string label, string background, string foreground, CrosshairView sample)
        {
            var title = OverlayWindow.Text(label, 12, foreground);
            title.VerticalAlignment = VerticalAlignment.Top;
            var surface = new Border
            {
                Background = OverlayWindow.Brush(background), CornerRadius = new CornerRadius(9),
                Padding = new Thickness(14), Margin = new Thickness(0, row * 12, 0, 0),
                Child = new Grid { ClipToBounds = true, Children = { title, sample } }
            };
            Grid.SetRow(surface, row);
            previews.Children.Add(surface);
        }

        void Changed()
        {
            if (loadingSettings) return;
            saved.Text = "";
            if (exportedCode) shareCode.Clear();
            codeStatus.Text = "";
            UpdateCrosshairPreview();
        }
    }

    private int ScreenHeight => System.Windows.Forms.Screen.FromHandle(
        new System.Windows.Interop.WindowInteropHelper(this).Handle).Bounds.Height;

    private void AddCodeControls(StackPanel panel)
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
        var export = Button("导出并复制", ExportCode, false);
        export.Margin = new Thickness(0);
        DockPanel.SetDock(export, Dock.Right);
        header.Children.Add(export);
        var import = Button("导入", ImportCode, true);
        DockPanel.SetDock(import, Dock.Right);
        header.Children.Add(import);
        var label = OverlayWindow.Text("CS2 准心代码", 13, "#E6E6EB", true);
        label.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(label);
        panel.Children.Add(header);
        AutomationProperties.SetLabeledBy(shareCode, label);
        StyleTextBox(shareCode);
        shareCode.FontFamily = new System.Windows.Media.FontFamily("Consolas");
        shareCode.TextWrapping = TextWrapping.Wrap;
        shareCode.MaxLength = 256;
        shareCode.ToolTip = "粘贴 CS 或 CSGO- 开头的准心代码，按回车导入";
        shareCode.TextChanged += (_, _) => { exportedCode = false; codeStatus.Text = ""; };
        shareCode.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) { ImportCode(); e.Handled = true; }
        };
        panel.Children.Add(shareCode);
        codeStatus.TextWrapping = TextWrapping.Wrap;
        codeStatus.Margin = new Thickness(0, 5, 0, 0);
        panel.Children.Add(codeStatus);

        void Status(string text, bool error = false)
        {
            codeStatus.Foreground = OverlayWindow.Brush(error ? "#FF928C" : "#B9DCCB");
            codeStatus.Text = text;
        }

        void ImportCode()
        {
            var style = CrosshairCode.Import(shareCode.Text, ScreenHeight);
            if (style == null)
            {
                Status("代码无效或版本不支持，请粘贴完整的 CS 或 CSGO- 准心代码。", true);
                shareCode.Focus();
                shareCode.SelectAll();
                return;
            }
            string code = shareCode.Text.Trim();
            LoadCrosshair(style with { OffsetX = (int)offsetX.Value, OffsetY = (int)offsetY.Value });
            shareCode.Text = code;
            Status(code.Length == 46 ? "已导入静态准心，保留本机位置校准。" : "已换算旧版准心，保留本机位置校准。");
        }

        void ExportCode()
        {
            var style = ReadCrosshair();
            if (!OverlayTextStyle.IsValidColor(style.Color) || !OverlayTextStyle.IsValidColor(style.OutlineColor))
            {
                Status("请先将主体和轮廓颜色设为有效的 #RRGGBB。", true);
                return;
            }
            shareCode.Text = CrosshairCode.Export(style, ScreenHeight);
            exportedCode = true;
            shareCode.Focus();
            shareCode.SelectAll();
            try
            {
                CopyCrosshairCode(shareCode.Text);
                Status("已复制。动态扩散和后坐力跟随均为 0。");
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                Status("已生成代码，剪贴板暂时不可用，请按 Ctrl+C 复制。", true);
            }
        }
    }

    private void LoadCrosshair(CrosshairAppearance style)
    {
        bool wasLoading = loadingSettings;
        loadingSettings = true;
        shareCode.Clear();
        codeStatus.Text = "";
        gameSettings = style.Cs2;
        bool game = gameSettings != null;
        sightType.ItemsSource = game ? GameShapes : LocalShapes;
        crosshairSize.Minimum = crosshairThickness.Minimum = game ? 0 : 1;
        crosshairSize.Maximum = game ? System.Math.Max(64, style.Size) : 30;
        crosshairThickness.Maximum = game ? 32 : 8;
        crosshairGap.Minimum = game ? System.Math.Min(-10, style.Gap) : 0;
        crosshairGap.Maximum = game ? System.Math.Max(128, style.Gap) : 20;
        sightType.SelectedIndex = style.Shape switch
        {
            CrosshairShape.Dot => 1, CrosshairShape.Ring => 2,
            CrosshairShape.Square => 3, CrosshairShape.Quad => 4, _ => 0
        };
        centerDot.SelectedIndex = style.Shape == CrosshairShape.CrossDot || gameSettings?.Dot == true ? 0 : 1;
        tShape.SelectedIndex = style.TShape ? 0 : 1;
        crosshairColor.Text = style.Color;
        crosshairOutline.SelectedIndex = !style.Outline ? 1 : style.HalfOutline ? 2 : 0;
        outlineColor.Text = style.OutlineColor;
        outlineOpacity.Value = style.OutlineOpacity;
        crosshairSize.Value = style.Size;
        crosshairThickness.Value = style.Thickness;
        crosshairGap.Value = style.Gap;
        crosshairOpacity.Value = style.Opacity;
        offsetX.Value = style.OffsetX;
        offsetY.Value = style.OffsetY;
        loadingSettings = wasLoading;
        if (!loadingSettings)
        {
            SetError("");
            UpdateCrosshairPreview();
        }
    }

    private CrosshairAppearance ReadCrosshair() => new()
    {
        Shape = sightType.SelectedIndex switch
        {
            1 => CrosshairShape.Dot, 2 => CrosshairShape.Ring,
            3 => CrosshairShape.Square, 4 => CrosshairShape.Quad,
            _ => centerDot.SelectedIndex == 0 ? CrosshairShape.CrossDot : CrosshairShape.Cross
        },
        Color = crosshairColor.Text.Trim().ToUpperInvariant(),
        OutlineColor = outlineColor.Text.Trim().ToUpperInvariant(), OutlineOpacity = (int)outlineOpacity.Value,
        Cs2 = gameSettings is null ? null : gameSettings with { Dot = centerDot.SelectedIndex == 0 },
        TShape = tShape.SelectedIndex == 0, Outline = crosshairOutline.SelectedIndex != 1,
        HalfOutline = crosshairOutline.SelectedIndex == 2, Size = (int)crosshairSize.Value,
        Thickness = (int)crosshairThickness.Value, Gap = (int)crosshairGap.Value, Opacity = (int)crosshairOpacity.Value,
        OffsetX = (int)offsetX.Value, OffsetY = (int)offsetY.Value
    };

    private void UpdateCrosshairPreview()
    {
        crosshairHint.Text = $"按 {currentSettings().CrosshairHotkey} 显示准心。" + (gameSettings == null
            ? "粘贴代码可导入，导出使用当前预览。"
            : $"按 {gameSettings.ScreenHeight}p 的数值编辑，预览按屏幕高度缩放。请保存设置。");
        var style = ReadCrosshair().Validated();
        var previewStyle = style.ForScreen(ScreenHeight);
        crosshairPreview.Update(previewStyle);
        crosshairDetail.Update(previewStyle);
        if (crosshairPane.Visibility == Visibility.Visible) CrosshairPreviewChanged?.Invoke(style);
    }
}
