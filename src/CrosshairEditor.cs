using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace FysZeRewardOverlay;

public sealed partial class SettingsWindow
{
    private int crosshairPageIndex;
    private readonly DockPanel crosshairPane = new() { Visibility = Visibility.Collapsed };
    private readonly CrosshairView crosshairPreview = new();
    private readonly CrosshairView crosshairDetail = new() { Zoom = 3 };
    private readonly TextBlock crosshairHint = OverlayWindow.Text("", 12, "#B9BCC4");
    private readonly ComboBox sightType = Choice("十字", "圆点", "空心圆");
    private readonly ComboBox crosshairOutline = Choice("完整轮廓", "无轮廓");
    private readonly ComboBox centerDot = Choice("是", "否");
    private readonly ComboBox tShape = Choice("是", "否");
    private readonly TextBox crosshairColor = new();
    private readonly TextBox outlineColor = new();
    private readonly Slider crosshairSize = CrosshairSlider(1, 30);
    private readonly Slider crosshairThickness = CrosshairSlider(1, 8);
    private readonly Slider crosshairGap = CrosshairSlider(0, 20);
    private readonly Slider crosshairOpacity = CrosshairSlider(0, 100);
    private readonly Slider outlineOpacity = CrosshairSlider(0, 100);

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
        Row("准心样式", sightType);
        ColorRow("颜色和透明度", crosshairColor, crosshairOpacity, CrosshairAppearance.DefaultColor);
        Row("轮廓", crosshairOutline);
        var outlineRow = ColorRow("轮廓颜色和透明度", outlineColor, outlineOpacity, "#000000");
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
            Enable(outlineRow, crosshairOutline.SelectedIndex == 0);
            Enable(thickness, sightType.SelectedIndex != 1);
            foreach (var row in new[] { dot, gap, tee }) Enable(row, cross);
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
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.85, GridUnitType.Star) });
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

        DockPanel Numeric(Slider slider, string name, bool percent = false)
        {
            var box = new TextBox { Width = 50, TextAlignment = TextAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            StyleTextBox(box);
            box.Padding = new Thickness(3, 6, 3, 6);
            box.ToolTip = $"{slider.Minimum}–{slider.Maximum} " + (percent ? "%" : "px");
            AutomationProperties.SetName(box, name + "数值");
            AutomationProperties.SetName(slider, name);
            var line = new DockPanel();
            if (percent)
            {
                var unit = OverlayWindow.Text(" %", 12, "#B9BCC4");
                DockPanel.SetDock(unit, Dock.Right);
                line.Children.Add(unit);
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
            var line = Numeric(opacity, name, true);
            var chip = new Border { Width = 40, Height = 20, CornerRadius = new CornerRadius(2) };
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
            UpdateCrosshairPreview();
        }
    }

    private void LoadCrosshair(CrosshairAppearance style)
    {
        sightType.SelectedIndex = style.Shape switch { CrosshairShape.Dot => 1, CrosshairShape.Ring => 2, _ => 0 };
        centerDot.SelectedIndex = style.Shape == CrosshairShape.CrossDot ? 0 : 1;
        tShape.SelectedIndex = style.TShape ? 0 : 1;
        crosshairColor.Text = style.Color;
        crosshairOutline.SelectedIndex = style.Outline ? 0 : 1;
        outlineColor.Text = style.OutlineColor;
        outlineOpacity.Value = style.OutlineOpacity;
        crosshairSize.Value = style.Size;
        crosshairThickness.Value = style.Thickness;
        crosshairGap.Value = style.Gap;
        crosshairOpacity.Value = style.Opacity;
    }

    private CrosshairAppearance ReadCrosshair() => new()
    {
        Shape = sightType.SelectedIndex switch
        {
            1 => CrosshairShape.Dot, 2 => CrosshairShape.Ring,
            _ => centerDot.SelectedIndex == 0 ? CrosshairShape.CrossDot : CrosshairShape.Cross
        },
        Color = crosshairColor.Text.Trim().ToUpperInvariant(),
        OutlineColor = outlineColor.Text.Trim().ToUpperInvariant(), OutlineOpacity = (int)outlineOpacity.Value,
        TShape = tShape.SelectedIndex == 0, Outline = crosshairOutline.SelectedIndex == 0, Size = (int)crosshairSize.Value,
        Thickness = (int)crosshairThickness.Value, Gap = (int)crosshairGap.Value, Opacity = (int)crosshairOpacity.Value
    };

    private void UpdateCrosshairPreview()
    {
        crosshairHint.Text = $"按 {shortcuts[5].Text} 在鼠标所在屏幕中央显示准心，再按一次隐藏。";
        var style = ReadCrosshair().Validated();
        crosshairPreview.Update(style);
        crosshairDetail.Update(style);
    }
}
