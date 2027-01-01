using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using static FysZeRewardOverlay.OverlayWindow;

namespace FysZeRewardOverlay;

internal sealed class RewardCard
{
    private readonly Border card = new();
    private readonly StackPanel content = new();
    private readonly Border moveOutline = new()
    {
        BorderBrush = Brush("#A4ED86"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(9), IsHitTestVisible = false
    };
    private readonly TextBlock heading = OverlayTypography.CreateText(OverlayField.Heading, "ZE  |  通关奖励");
    private readonly TextBlock title = OverlayTypography.CreateText(OverlayField.MapTitle, "等待地图信息");
    private readonly TextBlock map = OverlayTypography.CreateText(OverlayField.MapName, "");
    private readonly TextBlock stage = OverlayTypography.CreateText(OverlayField.Stage, "");
    private readonly TextBlock kzDifficulty = OverlayTypography.CreateText(OverlayField.KzDifficulty, "");
    private readonly TextBlock kzMode = OverlayTypography.CreateText(OverlayField.KzMode, "");
    private readonly TextBlock unavailable = OverlayTypography.CreateText(OverlayField.Unavailable, DisplayInfo.UnavailableText);
    private readonly TextBlock reason = OverlayTypography.CreateText(OverlayField.ErrorDetail, "");
    private readonly TextBlock source = OverlayTypography.CreateText(OverlayField.Source, "");
    private readonly TextBlock hint = OverlayTypography.CreateText(OverlayField.HotkeyHint, "");
    private readonly List<(OverlayField Field, TextBlock Text, OverlayTextStyle Default)> styledText = new();
    private static readonly OverlayField[] RewardFields = { OverlayField.RankPasses, OverlayField.RankDamage,
        OverlayField.EconPasses, OverlayField.EconDamage, OverlayField.RoundTime, OverlayField.RankIntern,
        OverlayField.EconIntern, OverlayField.MapPoints, OverlayField.PlayerCount };
    private static readonly string[] RewardLabels = { "通关云点", "云点转化比", "通关龙晶", "龙晶转化比",
        "回合用时", "云点低保", "龙晶低保", "换图云点", "服务器人数" };
    private static readonly OverlayTextStyle RewardLabelStyle = new(32, "#AEAEAE", 400);
    private readonly TextBlock[] values = new TextBlock[RewardFields.Length];
    private readonly Grid[] fieldRows = new Grid[RewardFields.Length];
    private readonly Grid rankProgress = CreateProgressBar();
    private readonly Grid econProgress = CreateProgressBar();
    private DamageProgress? lastRankProgress;
    private DamageProgress? lastEconProgress;
    private readonly DockPanel top = new() { Margin = new Thickness(0, 0, 0, 12) };
    private readonly StackPanel footer = new();
    private readonly ContextMenu moveMenu = new() { Background = Brush("#1C2734"), BorderBrush = Brush("#324354") };
    private readonly MenuItem selectFileItem;
    private readonly Dictionary<OverlayField, FrameworkElement> displayRows = new();
    private readonly StackPanel unavailablePanel = new();
    private Settings settings = new();
    private DisplayInfo? lastDisplay;
    private bool inputUnavailable;
    private bool demo;

    internal FrameworkElement Element => card;
    internal static DisplayInfo Sample { get; } = new(true, "ze_ffxii_westersand_v7_t", "最终幻想 XII · 西沙", 4,
        new(18, 20000, 12, 24000, 0.6m, 0.5m), "演示数据 · 非当前游戏", "伤害转化比 = 伤害 : 1 点货币")
        { Kills = 20, RoundDamage = 23500, Estimate = new(635, false, 42), PlayerCount = 56 };

    internal RewardCard(Action openSettings, Action toggleLock, Action selectBroadcastFile)
    {
        content.Width = 344;
        content.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 3, ShadowDepth = 1, Opacity = 0.8 };
        var layers = new Grid();
        layers.Children.Add(content);
        layers.Children.Add(moveOutline);
        card.Child = layers;
        content.Margin = new Thickness(18, 2, 18, 2);
        card.CornerRadius = new CornerRadius(9);
        card.Margin = new Thickness(2);

        RegisterText(OverlayField.Heading, heading);
        RegisterText(OverlayField.MapTitle, title);
        RegisterText(OverlayField.MapName, map);
        RegisterText(OverlayField.Stage, stage);
        RegisterText(OverlayField.Unavailable, unavailable);
        RegisterText(OverlayField.ErrorDetail, reason);
        RegisterText(OverlayField.Source, source);
        RegisterText(OverlayField.HotkeyHint, hint);
        heading.TextWrapping = TextWrapping.Wrap;
        title.TextWrapping = TextWrapping.Wrap;
        map.TextWrapping = TextWrapping.Wrap;
        source.TextWrapping = TextWrapping.Wrap;
        unavailable.TextWrapping = TextWrapping.Wrap;
        top.Children.Add(heading);
        content.Children.Add(top);
        displayRows.Add(OverlayField.MapTitle, title);
        map.Margin = new Thickness(0, 0, 0, 8);
        displayRows.Add(OverlayField.MapName, map);
        stage.Margin = new Thickness(0, 0, 0, 12);
        displayRows.Add(OverlayField.Stage, stage);
        kzDifficulty.TextWrapping = TextWrapping.Wrap;
        displayRows.Add(OverlayField.KzDifficulty, kzDifficulty);
        displayRows.Add(OverlayField.KzMode, kzMode);

        for (int i = 0; i < RewardFields.Length; i++)
        {
            var field = RewardFields[i];
            var row = new Grid { Margin = new Thickness(0, 0, 0, i == 1 ? 3 : 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = new TextBlock
            {
                Text = RewardLabels[i], VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0)
            };
            RegisterText(field, label, RewardLabelStyle);
            row.Children.Add(label);
            values[i] = OverlayTypography.CreateText(field, "—");
            RegisterText(field, values[i]);
            Grid.SetColumn(values[i], 1);
            row.Children.Add(values[i]);
            if (field is OverlayField.RankPasses or OverlayField.EconPasses)
            {
                var progress = field == OverlayField.RankPasses ? rankProgress : econProgress;
                row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(progress, 1);
                Grid.SetColumn(progress, 1);
                row.Children.Add(progress);
            }
            fieldRows[i] = row;
            displayRows.Add(field, row);
        }
        foreach (var field in settings.DisplayOrder) content.Children.Add(displayRows[field]);
        unavailable.Margin = new Thickness(0, 0, 0, 8);
        unavailablePanel.Children.Add(unavailable);
        reason.TextWrapping = TextWrapping.Wrap;
        reason.Margin = new Thickness(0, 0, 0, 10);
        unavailablePanel.Children.Add(reason);
        content.Children.Add(unavailablePanel);
        footer.Children.Add(new Border { Height = 1, Background = Brush("#324354"), Margin = new Thickness(0, 0, 0, 8) });
        footer.Children.Add(source);
        hint.TextWrapping = TextWrapping.Wrap;
        footer.Children.Add(hint);
        content.Children.Add(footer);

        moveMenu.PlacementTarget = card;
        moveMenu.SizeChanged += (_, _) => moveMenu.Clip = new RectangleGeometry(new Rect(moveMenu.RenderSize), 8, 8);
        moveMenu.Items.Add(CreateMoveMenuItem(OverlayField.SettingsButton, openSettings));
        moveMenu.Items.Add(CreateMoveMenuItem(OverlayField.LockButton, toggleLock));
        selectFileItem = CreateMoveMenuItem(OverlayField.SelectFileButton, selectBroadcastFile);
        moveMenu.Items.Add(selectFileItem);
    }

    private void RegisterText(OverlayField field, TextBlock text, OverlayTextStyle? defaults = null) =>
        styledText.Add((field, text, defaults ?? OverlayTypography.DefaultFor(field)));

    internal static string? MoveMenuLabel(OverlayField field) => field switch
    {
        OverlayField.SettingsButton => "设置…",
        OverlayField.LockButton => "锁定悬浮窗",
        OverlayField.SelectFileButton => BroadcastFiles.SelectLabel,
        _ => null
    };

    private MenuItem CreateMoveMenuItem(OverlayField field, Action action)
    {
        string text = MoveMenuLabel(field)!;
        var label = OverlayTypography.CreateText(field, text);
        RegisterText(field, label);
        var item = new MenuItem { Header = label, Padding = new Thickness(6, 4, 6, 4) };
        System.Windows.Automation.AutomationProperties.SetName(item, text);
        item.Click += (_, _) => action();
        return item;
    }

    internal void OpenMoveMenu() => moveMenu.IsOpen = true;

    internal void Render(DisplayInfo info, bool fileUnavailable, bool isDemo)
    {
        inputUnavailable = fileUnavailable;
        demo = isDemo;
        lastDisplay = info;
        title.Text = info.Title;
        title.ToolTip = title.Text;
        map.Text = info.Map;
        map.ToolTip = info.Map;
        stage.Text = info.Stage is int number ? "第 " + number + " 关" + (info.StageInferred ? "（比分推断）" : "") : "";
        unavailable.Text = info.InferredStageMissingReward ? DisplayInfo.InferredStageUnavailableText
            : settings.MapSource == MapSource.Gsi && info.Map.Length > 0 && !inputUnavailable
                ? "当前无法获取关卡奖励" : DisplayInfo.UnavailableText;
        unavailablePanel.Visibility = info.Available ? Visibility.Collapsed : Visibility.Visible;
        if (info.Reward is { } reward)
        {
            DamageProgress? Progress(int ratio) => settings.UseNativeDamage
                ? DamageProgress.FromDamage(info.RoundDamage, ratio)
                : DamageProgress.Calculate(info.Kills, ratio);
            var rank = Progress(reward.RankDamage);
            var econ = Progress(reward.EconDamage);
            bool belowMinimum = info.PlayerCount < GameStatistics.RequiredPlayers;
            SetPassReward(values[0], rankProgress, belowMinimum ? 0 : reward.GetRankPasses(settings.IsSvip, rank?.Bonus ?? 0),
                belowMinimum ? null : rank, lastRankProgress);
            values[1].Text = DisplayInfo.Ratio(reward.RankDamage);
            SetPassReward(values[2], econProgress, reward.EconPasses, econ, lastEconProgress);
            values[3].Text = DisplayInfo.Ratio(reward.EconDamage);
            var estimate = info.Estimate;
            values[4].Text = estimate?.TimeText ?? "—";
            bool noMinimum = belowMinimum || estimate?.MinimumAwarded == false;
            values[5].Text = noMinimum ? "0" : estimate?.Minimum(reward.RankIntern)?.ToString() ?? "—";
            values[6].Text = noMinimum ? "0" : estimate?.Minimum(reward.EconIntern)?.ToString() ?? "—";
            values[7].Text = estimate?.MapPoints.ToString() ?? "—";
            values[8].Text = info.PlayerCount is int n ? belowMinimum ? $"{n} 人 · 不足" : $"{n} 人" : "未确认";
            lastRankProgress = rank;
            lastEconProgress = econ;
        }
        else lastRankProgress = lastEconProgress = null;
        if (info.Kz is { } kz) RenderKzText(kz);
        reason.Text = info.Detail + (inputUnavailable ? "\n可从系统托盘选择" + BroadcastFiles.DisplayName + "，或按 " + settings.SettingsHotkey + " 打开设置。" : "");
        source.Text = info.Available ? info.Source : "等待有效的 ZE 地图与关卡";
        if (!demo && settings.MapSource == MapSource.Gsi)
            source.Text = info.Available
                ? (info.StageInferred ? "GSI 比分推断  |  " : "地图 · CS2 GSI  |  ") + info.Source
                : "地图来源 · CS2 GSI";
        ApplySourceColor();
        source.ToolTip = info.Detail;
        ApplyInformationVisibility();
    }

    private void RenderKzText(KzOverlayInfo info)
    {
        kzDifficulty.Text = "难度 ";
        if (info.DifficultyStatus.Length > 0) kzDifficulty.Inlines.Add(info.DifficultyStatus);
        if (info.VnlTier is int vnl) AddTier(vnl, KzMode.Vnl);
        if (info.VnlTier.HasValue && info.CkzTier.HasValue) kzDifficulty.Inlines.Add(" | ");
        if (info.CkzTier is int ckz) AddTier(ckz, KzMode.Ckz);
        string mode = KzTypography.ModeName(info.Mode);
        kzMode.Text = "";
        kzMode.Inlines.Add(info.Mode == KzMode.Auto ? new Run(mode) : Colored(mode));

        void AddTier(int tier, KzMode mode)
        {
            kzDifficulty.Inlines.Add(Colored($"T{tier}"));
            kzDifficulty.Inlines.Add("(");
            kzDifficulty.Inlines.Add(Colored(KzTypography.ModeName(mode)));
            kzDifficulty.Inlines.Add(")");
        }

        Run Colored(string token) => new(token)
        {
            Foreground = Brush(settings.KzTextColors.GetValueOrDefault(token, KzTypography.DefaultColor(token)))
        };
    }

    private static Grid CreateProgressBar()
    {
        var bar = new Grid { Height = 4, Margin = new Thickness(0, 3, 0, 0), Visibility = Visibility.Collapsed };
        var track = new Border { Background = Brush("#66AEAEAE"), CornerRadius = new CornerRadius(2) };
        bar.Children.Add(track);
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), RenderTransform = new ScaleTransform(0, 1) });
        return bar;
    }

    private static void SetPassReward(TextBlock text, Grid bar, long baseReward, DamageProgress? progress, DamageProgress? previous)
    {
        text.Text = baseReward.ToString(CultureInfo.CurrentCulture);
        bar.Visibility = progress.HasValue ? Visibility.Visible : Visibility.Collapsed;
        var fill = (ScaleTransform)((Border)bar.Children[1]).RenderTransform;
        if (progress is not { } result)
        {
            fill.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            fill.ScaleX = 0;
            return;
        }
        string remaining = result.RemainingThousands.ToString("0.###", CultureInfo.CurrentCulture);
        text.Text = $"{baseReward}+{result.Bonus}";
        text.Inlines.Add(new Run($" [{remaining}↑]") { Foreground = Brush("#AEAEAE") });
        if (previous == result) return;
        double start = fill.ScaleX;
        fill.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        fill.ScaleX = result.Fraction;
        if (previous is { } prior && result.Bonus > prior.Bonus && bar.IsLoaded && SystemParameters.ClientAreaAnimation)
        {
            var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(start, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(170))));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(result.Fraction, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(250))));
            fill.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        }
    }

    private void ApplyInformationVisibility()
    {
        static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
        var info = lastDisplay;
        bool kz = info?.Kz is not null;
        title.Visibility = Show(!settings.Hides(OverlayField.MapTitle) && !string.IsNullOrWhiteSpace(info?.Title));
        map.Visibility = Show(!settings.Hides(OverlayField.MapName) && !string.IsNullOrWhiteSpace(info?.Map));
        stage.Visibility = Show(!kz && info?.Stage.HasValue == true && !settings.Hides(OverlayField.Stage));
        kzDifficulty.Visibility = Show(kz && !settings.Hides(OverlayField.KzDifficulty));
        kzMode.Visibility = Show(kz && !settings.Hides(OverlayField.KzMode));
        for (int i = 0; i < RewardFields.Length; i++)
            fieldRows[i].Visibility = Show(info?.Reward is not null && !settings.Hides(RewardFields[i]));
        reason.Visibility = Show(!settings.Hides(OverlayField.ErrorDetail));
        source.Visibility = Show(!kz && !settings.Hides(OverlayField.Source));
        hint.Visibility = Show(!settings.Hides(OverlayField.HotkeyHint));
        footer.Visibility = Show(source.Visibility == Visibility.Visible || hint.Visibility == Visibility.Visible);
        bool allHidden = info?.Available == true && settings.Hides(OverlayField.Heading) && footer.Visibility == Visibility.Collapsed;
        if (allHidden)
        {
            foreach (var row in displayRows.Values) allHidden &= row.Visibility == Visibility.Collapsed;
        }
        bool needsMoveHandle = allHidden && !settings.Locked;
        string game = kz ? "KZ" : "ZE";
        heading.Text = game + (needsMoveHandle ? "  |  拖动模式" : kz ? "  |  地图信息" : "  |  通关奖励");
        top.Visibility = Show(!settings.Hides(OverlayField.Heading) || needsMoveHandle);
        selectFileItem.Visibility = Show(inputUnavailable && !settings.Locked);
        ApplyRowSpacing(content);
        ApplyRowSpacing(unavailablePanel);
        SetTopMargin(hint, 5 + (source.Visibility == Visibility.Visible ? settings.RowSpacing : 0));
        ApplyColumnSpacing();
        // With every normal field hidden, keep the window invisible until edit mode or an error.
        card.Opacity = allHidden && settings.Locked ? 0 : 1;
    }

    private void ApplyRowSpacing(Panel panel)
    {
        bool followsVisibleRow = false;
        foreach (FrameworkElement row in panel.Children)
        {
            double baseTop = row == map ? 4 : row == unavailable ? 3 : row == footer ? 7 : 0;
            SetTopMargin(row, baseTop + (followsVisibleRow ? settings.RowSpacing : 0));
            followsVisibleRow |= row.Visibility == Visibility.Visible;
        }
    }

    private static void SetTopMargin(FrameworkElement element, double top)
    {
        var margin = element.Margin;
        margin.Top = top;
        element.Margin = margin;
    }

    private void ApplyColumnSpacing()
    {
        double width = 344;
        if (lastDisplay?.Kz is not null)
        {
            content.Width = width;
            return;
        }
        double numberWidth = 0, labelWidth = 0;
        for (int i = 0; i < RewardFields.Length; i++)
        {
            if (settings.Hides(RewardFields[i])) continue;
            width = Math.Max(width, values[i].FontSize * 10);
            if (fieldRows[i].Visibility != Visibility.Visible) continue;
            var label = fieldRows[i].Children[0];
            var unconstrained = new Size(double.PositiveInfinity, double.PositiveInfinity);
            label.Measure(unconstrained);
            values[i].Measure(unconstrained);
            labelWidth = Math.Max(labelWidth, label.DesiredSize.Width);
            numberWidth = Math.Max(numberWidth, values[i].DesiredSize.Width);
        }

        if (numberWidth == 0)
        {
            content.Width = width;
            return;
        }

        foreach (var row in fieldRows) row.ColumnDefinitions[1].Width = new GridLength(numberWidth);
        content.Width = Math.Max(width + settings.ColumnSpacing, labelWidth + numberWidth);
    }

    internal void ApplyAppearance(Settings next)
    {
        bool svipChanged = settings.IsSvip != next.IsSvip;
        bool damageModeChanged = settings.UseNativeDamage != next.UseNativeDamage;
        if (damageModeChanged) lastRankProgress = lastEconProgress = null;
        if (!settings.DisplayOrder.AsSpan().SequenceEqual(next.DisplayOrder))
        {
            for (int i = 0; i < next.DisplayOrder.Length; i++)
            {
                var row = displayRows[next.DisplayOrder[i]];
                int index = i + 1; // The title bar stays above the sortable rows.
                if (content.Children[index] == row) continue;
                content.Children.Remove(row);
                content.Children.Insert(index, row);
            }
        }
        settings = next;
        var fontFamily = FontCatalog.Resolve(settings.OverlayFontFamily);
        TextElement.SetFontFamily(card, fontFamily);
        moveMenu.FontFamily = fontFamily;
        foreach (var (field, text, defaults) in styledText)
            OverlayTypography.Apply(text, settings.TextStyleFor(field).WithFallback(defaults));
        var alignment = settings.ValueAlignment switch
        {
            RewardValueAlignment.Left => TextAlignment.Left,
            RewardValueAlignment.Center => TextAlignment.Center,
            _ => TextAlignment.Right
        };
        foreach (var value in values) value.TextAlignment = alignment;
        ((Border)rankProgress.Children[1]).Background = values[0].Foreground;
        ((Border)econProgress.Children[1]).Background = values[2].Foreground;
        ApplySourceColor();
        double backgroundOpacity = settings.Locked ? settings.BackgroundOpacity : Math.Max(0.15, settings.BackgroundOpacity);
        card.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(backgroundOpacity * 255), 13, 20, 28));
        moveOutline.Visibility = settings.Locked ? Visibility.Collapsed : Visibility.Visible;
        if (settings.Locked) moveMenu.IsOpen = false;
        content.LayoutTransform = new ScaleTransform(settings.Scale, settings.Scale);
        hint.Text = settings.ToggleHotkey + " 显隐   ·   " + settings.MoveHotkey + " 拖动";
        if (lastDisplay?.Kz is { } kz) RenderKzText(kz);
        if ((svipChanged || damageModeChanged) && lastDisplay is { } info) Render(info, inputUnavailable, demo);
        else ApplyInformationVisibility();
    }

    private void ApplySourceColor()
    {
        var color = settings.TextStyleFor(OverlayField.Source).Color ??
            (lastDisplay?.Source.StartsWith("离线") == true ? "#F4D799" : OverlayTypography.DefaultFor(OverlayField.Source).Color!);
        source.Foreground = Brush(color);
    }

    internal bool FileActionVisible => selectFileItem.Visibility == Visibility.Visible;
    internal bool UsesFont(string family) => values[0].FontFamily.Source == family;

    internal bool ShowsCustomTypography()
    {
        var rankLabel = (TextBlock)fieldRows[0].Children[0];
        return values[0].FontSize == 31 && values[0].FontWeight == FontWeights.ExtraBold &&
            rankLabel.FontSize == 31 && rankLabel.Foreground.ToString() == "#FFABCDEF" &&
            values[2].FontSize == 20 && values[2].FontWeight == FontWeights.Medium &&
            source.Foreground.ToString() == "#FF123456" && unavailable.FontSize == 20;
    }

    internal bool ShowsExpectedFields() => map.Visibility == Visibility.Collapsed &&
        fieldRows[1].Visibility == Visibility.Collapsed && source.Visibility == Visibility.Collapsed &&
        fieldRows[0].Visibility == Visibility.Visible;

    internal bool ShowsUnavailableMessage() => unavailablePanel.Visibility == Visibility.Visible &&
        unavailable.Text == DisplayInfo.UnavailableText && card.Opacity == 1;
}
