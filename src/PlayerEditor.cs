using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace FysZeRewardOverlay;

public sealed partial class SettingsWindow
{
    private readonly RadioButton playerTab;
    private readonly RadioButton displayPlayerTab;
    private readonly DockPanel playerPane = new() { Visibility = Visibility.Collapsed };
    private readonly PlayerCard playerPreview = new();
    private readonly TextBlock playerNote = OverlayWindow.Text("", 12, "#B8C3D1");
    private readonly ComboBox playerFonts = new();
    private readonly TextStyleEditor<PlayerField> playerStyles;
    private readonly Slider playerScale = CreateScaleSlider();
    private readonly Slider playerOpacity = new() { Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true };
    private readonly Slider playerSpacing = new() { Maximum = Settings.MaxRowSpacing, TickFrequency = 1, IsSnapToTickEnabled = true };
    private readonly Dictionary<PlayerField, CheckBox> playerFields = new();
    private readonly Dictionary<PlayerHost, RadioButton> playerHosts = new();

    private TextStyleEditor<PlayerField> BuildPlayerEditor(StackPanel panel)
    {
        Label(panel, "玩家数据跟随哪个窗口");
        var options = new WrapPanel();
        foreach (var (host, name) in new[] { (PlayerHost.Parameters, "地图参数悬浮窗"), (PlayerHost.Rewards, "奖励与 KZ 悬浮窗") })
        {
            var button = Option(name, "PlayerHost");
            playerHosts.Add(host, button);
            options.Children.Add(button);
            button.Checked += (_, _) => UpdatePreview();
        }
        panel.Children.Add(options);
        Note(panel, "仅在 GSI 识别到 de_ 或 cs_ 地图时生效。沿用所选窗口的位置和快捷键，数据样式独立设置。");
        AddFontPicker(panel, playerFonts);
        var styles = new TextStyleEditor<PlayerField>(this, panel, PlayerAppearance.Labels, PlayerAppearance.DefaultFor);
        Section(panel, "布局");
        AddSlider(panel, "上下行间距", playerSpacing, "调整玩家数据行间距", " px");
        AddSlider(panel, "背景不透明度", playerOpacity, "0% 时仅显示文字");
        AddSlider(panel, "整体缩放", playerScale, "缩放玩家数据和背景");
        playerFonts.SelectionChanged += (_, _) => UpdatePreview();
        foreach (var slider in new[] { playerSpacing, playerOpacity, playerScale })
            slider.ValueChanged += (_, _) => UpdatePreview();

        var heading = OverlayWindow.Text("玩家数据预览", 15, "#F0F0F2", true);
        DockPanel.SetDock(heading, Dock.Top);
        playerPane.Children.Add(heading);
        playerNote.TextWrapping = TextWrapping.Wrap;
        playerNote.Margin = new Thickness(0, 10, 0, 14);
        DockPanel.SetDock(playerNote, Dock.Top);
        playerPane.Children.Add(playerNote);
        playerPane.Children.Add(new Border
        {
            Background = OverlaySettingsPreview.GridBackground, CornerRadius = new CornerRadius(9), Padding = new Thickness(8),
            Child = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = playerPreview }
        });
        return styles;
    }

    private void BuildPlayerFields(StackPanel panel)
    {
        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        actions.Children.Add(Button("显示全部", () => SetFields(_ => true), false));
        actions.Children.Add(Button("仅常用项", () => SetFields(item => item.Common), false));
        actions.Children.Add(Button("恢复默认", () => SetFields(item => item.Default), false));
        panel.Children.Add(actions);
        Note(panel, "爆头率按已接收到的回合爆头击杀数 ÷ 击杀数计算。未提供的数据或尚无击杀时显示 —。切图后重新统计。");
        foreach (var (title, items) in PlayerItem.Groups)
        {
            Label(panel, title);
            var group = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 12) };
            foreach (var item in items)
            {
                var check = new CheckBox { Content = item.Label, Style = (Style)FindResource("VisibilitySwitch"), MinHeight = 34 };
                check.Checked += (_, _) => Changed();
                check.Unchecked += (_, _) => Changed();
                playerFields.Add(item.Field, check);
                group.Children.Add(check);
            }
            panel.Children.Add(group);
        }
        Note(panel, "武器和回合状态需要 GSI。配置更新后请重启正在运行的 CS2。K/D 和 KDA 在零死亡时按 1 次死亡计算。");

        void SetFields(System.Func<PlayerItem, bool> show)
        {
            loadingSettings = true;
            try
            {
                foreach (var item in PlayerItem.All) playerFields[item.Field].IsChecked = show(item);
            }
            finally { loadingSettings = false; }
            Changed();
        }
        void Changed()
        {
            if (loadingSettings) return;
            saved.Text = "";
            UpdatePlayerPreview();
        }
    }

    private void LoadPlayer(PlayerAppearance appearance)
    {
        playerHosts[appearance.Host].IsChecked = true;
        playerFonts.SelectedValue = FontCatalog.Resolve(appearance.FontFamily).Source;
        playerScale.Value = appearance.Scale * 100;
        playerOpacity.Value = appearance.BackgroundOpacity * 100;
        playerSpacing.Value = appearance.RowSpacing;
        foreach (var (field, check) in playerFields) check.IsChecked = !appearance.HiddenFields.Contains(field);
        playerStyles.Load(appearance.Styles);
    }

    private PlayerAppearance ReadPlayer() => new()
    {
        Host = playerHosts[PlayerHost.Rewards].IsChecked == true ? PlayerHost.Rewards : PlayerHost.Parameters,
        FontFamily = (playerFonts.SelectedItem as FontOption)?.Name ?? FontCatalog.DefaultName,
        Scale = playerScale.Value / 100, BackgroundOpacity = playerOpacity.Value / 100, RowSpacing = (int)playerSpacing.Value,
        HiddenFields = playerFields.Where(p => p.Value.IsChecked != true).Select(p => p.Key).ToHashSet(),
        Styles = playerStyles.Read()
    };

    private void UpdatePlayerPreview()
    {
        var style = ReadPlayer();
        playerNote.Text = style.Host == PlayerHost.Parameters
            ? $"参数窗 · {shortcuts[3].Text} 显隐，{shortcuts[4].Text} 拖动。沿用参数窗的自动显示和自动关闭设置。"
            : $"奖励窗 · {shortcuts[0].Text} 显隐，{shortcuts[1].Text} 拖动。玩家数据仅在桌面显示。";
        if (playerTab.IsChecked == true && pageHost.Content == pages[1].Page && style.HiddenFields.Remove(playerStyles.Target))
            playerNote.Text += " 当前项已隐藏，仅在此处预览。";
        if (style.HiddenFields.Count == PlayerItem.All.Length) playerNote.Text += " 所有项目均已隐藏。";
        playerPreview.Render(PlayerSnapshot.Sample, style);
    }
}
