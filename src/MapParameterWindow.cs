using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static FysZeRewardOverlay.OverlayWindow;
using Screen = System.Windows.Forms.Screen;

namespace FysZeRewardOverlay;

internal sealed class MapParameterWindow : Window
{
    private readonly MapParameterRepository repository = new();
    private readonly Viewbox view = new() { StretchDirection = StretchDirection.DownOnly };
    private CancellationTokenSource? pending;
    private string? currentMap;
    private MapParameterResult? currentResult;
    private readonly PlayerCard playerCard = new();
    private PlayerSnapshot? player;
    private PlayerAppearance playerAppearance = new();
    private string hotkey = "";
    private ParameterAppearance appearance = new();
    private ParameterPosition? position;
    private (Point Cursor, Point Window)? dragStart;
    private string? moveShortcut;
    internal bool MoveEnabled => moveShortcut is not null;
    internal event Action<ParameterPosition>? PositionSaved;
    internal event Action? LockRequested;

    internal MapParameterWindow()
    {
        Title = "ZE 地图参数";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = ShowActivated = false;
        Topmost = UseLayoutRounding = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = view;
        SourceInitialized += (_, _) => Native.SetClickThrough(new WindowInteropHelper(this).Handle, true);
        SizeChanged += (_, _) => Place();
        MouseLeftButtonDown += (_, e) =>
        {
            if (!MoveEnabled || !CaptureMouse()) return;
            dragStart = (PointToScreen(e.GetPosition(this)), PointToScreen(new Point()));
            e.Handled = true;
        };
        MouseMove += (_, e) =>
        {
            if (!dragStart.HasValue) return;
            if (e.LeftButton != MouseButtonState.Pressed) { ReleaseMouseCapture(); return; }
            MoveDragTo(PointToScreen(e.GetPosition(this)));
        };
        MouseLeftButtonUp += (_, _) => { if (IsMouseCaptured) ReleaseMouseCapture(); };
        LostMouseCapture += (_, _) => CompleteDrag();
        KeyDown += (_, e) => { if (MoveEnabled && e.Key == Key.Escape) LockRequested?.Invoke(); };
        MouseRightButtonUp += (_, _) => { if (MoveEnabled) LockRequested?.Invoke(); };
        Closed += (_, _) => { CancelRequest(); repository.Dispose(); };
    }

    private void MoveDragTo(Point cursor)
    {
        if (dragStart is not { } start) return;
        var target = start.Window + (cursor - start.Cursor);
        Native.MoveWindow(new WindowInteropHelper(this).Handle, (int)Math.Round(target.X), (int)Math.Round(target.Y));
    }

    private void CompleteDrag()
    {
        if (dragStart is not { } start) return;
        dragStart = null;
        var point = PointToScreen(new Point());
        if (point == start.Window) return;
        position = new ParameterPosition((int)Math.Round(point.X), (int)Math.Round(point.Y));
        Place();
        point = PointToScreen(new Point());
        position = new ParameterPosition((int)Math.Round(point.X), (int)Math.Round(point.Y));
        PositionSaved?.Invoke(position.Value);
    }

    internal void SetMoveMode(string? shortcut)
    {
        if (moveShortcut == shortcut) return;
        if (IsMouseCaptured) ReleaseMouseCapture();
        moveShortcut = shortcut;
        Cursor = MoveEnabled ? Cursors.SizeAll : null;
        Native.SetClickThrough(new WindowInteropHelper(this).Handle, !MoveEnabled);
        if (player is not null) playerCard.Render(player, playerAppearance, MoveEnabled);
        else if (currentResult is not null && currentMap is not null) Render(currentResult, hotkey);
    }

    internal void SetPosition(ParameterPosition? next)
    {
        if (next == position) return;
        position = next;
        Place();
    }

    private void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || dragStart.HasValue || ActualWidth <= 0 || ActualHeight <= 0) return;
        var area = position is { } saved
            ? Screen.FromPoint(new System.Drawing.Point(saved.X, saved.Y)).WorkingArea
            : Screen.FromHandle(handle).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        view.MaxWidth = area.Width / dpi.DpiScaleX;
        view.MaxHeight = area.Height / dpi.DpiScaleY;
        int dx = Math.Max(0, area.Width - (int)Math.Round(ActualWidth * dpi.DpiScaleX));
        int dy = Math.Max(0, area.Height - (int)Math.Round(ActualHeight * dpi.DpiScaleY));
        int x = position is { } p ? Math.Clamp(p.X, area.Left, area.Left + dx) : area.Left + dx / 2;
        int y = position is { } q ? Math.Clamp(q.Y, area.Top, area.Top + dy) : area.Top + dy / 2;
        Native.MoveWindow(handle, x, y);
    }

    private void CancelRequest()
    {
        pending?.Cancel();
        pending?.Dispose();
        pending = null;
    }

    internal void Dismiss()
    {
        CancelRequest();
        SetMoveMode(null);
        currentMap = null;
        currentResult = null;
        player = null;
        Fade(false);
    }

    private void Fade(bool show)
    {
        double from = IsVisible ? view.Opacity : 0;
        double to = show ? 1 : 0;
        view.BeginAnimation(OpacityProperty, null);
        view.Opacity = from;
        if (show && !IsVisible) Show();
        view.Opacity = to;
        if (!SystemParameters.ClientAreaAnimation || Math.Abs(from - to) < 0.001)
        {
            if (!show) Hide();
            return;
        }
        var fade = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(show ? 180 : 150))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        };
        if (!show) fade.Completed += (_, _) => { if (currentMap is null && IsVisible) Hide(); };
        view.BeginAnimation(OpacityProperty, fade);
    }

    internal void DisplayPlayer(string map, PlayerSnapshot snapshot, PlayerAppearance style)
    {
        CancelRequest();
        bool opening = currentMap is null;
        currentMap = map;
        currentResult = null;
        player = snapshot;
        playerAppearance = style;
        Title = "CS2 玩家数据";
        playerCard.Render(snapshot, style, MoveEnabled);
        if (view.Child != playerCard) view.Child = playerCard;
        if (opening) { Fade(true); Place(); }
    }

    internal async void Display(Broadcast game, string shortcut, bool demo, ParameterAppearance style)
    {
        if (!game.IsZe) { Dismiss(); return; }
        Title = "ZE 地图参数";
        player = null;
        bool styleChanged = appearance != style;
        appearance = style;
        if (currentMap == game.Map)
        {
            if (styleChanged || shortcut != hotkey) Render(currentResult!, shortcut);
            return;
        }

        CancelRequest();
        bool opening = currentMap is null;
        currentMap = game.Map;
        Render(MapParameterRepository.Local(game.Map, demo ? "演示" : "正在更新"), shortcut);
        if (opening) { Fade(true); Place(); }
        if (demo) return;

        pending = new CancellationTokenSource();
        var token = pending.Token;
        try
        {
            var result = await repository.GetAsync(game.Map, token);
            if (!token.IsCancellationRequested) Render(result, hotkey);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void Render(MapParameterResult result, string shortcut)
    {
        currentResult = result;
        hotkey = shortcut;
        view.Child = CreateCard(currentMap!, result, shortcut, appearance, moveShortcut);
    }

    internal static FrameworkElement CreateCard(string map, MapParameterResult result, string shortcut, ParameterAppearance style, string? moveShortcut = null)
    {
        TextBlock Styled(ParameterText field, string text)
        {
            var block = Text(text, 15, "#FFFFFF");
            OverlayTypography.Apply(block, style.Style(field));
            block.TextWrapping = TextWrapping.Wrap;
            return block;
        }
        Brush BackgroundBrush(string color)
        {
            var brush = Brush(color);
            brush.Opacity = style.BackgroundOpacity;
            return brush;
        }
        var panel = new StackPanel();
        var header = new DockPanel();
        if (style.Shows(ParameterField.Heading))
            header.Children.Add(Styled(ParameterText.Heading, "ZE   |   地图参数"));
        if (style.Shows(ParameterField.Source))
        {
            var source = Styled(ParameterText.Note, result.Status);
            if (result.IsTemplate) source.Foreground = Brush("#FFD38B");
            source.HorizontalAlignment = HorizontalAlignment.Right;
            header.Children.Add(source);
        }
        if (header.Children.Count > 0) panel.Children.Add(header);
        if (style.Shows(ParameterField.Map))
        {
            var title = Styled(ParameterText.Map, map.Length == 0 ? "未识别地图" : map);
            title.Margin = new Thickness(0, header.Children.Count > 0 ? 4 : 0, 0, 0);
            panel.Children.Add(title);
        }

        bool usedTemplate = false;
        Section("基础参数", ParameterItem.Basic);
        Section("僵尸技能", ParameterItem.Skills);
        bool showArmorNote = style.Shows(ParameterField.ArmoredDamage | ParameterField.ArmorNote);
        if (showArmorNote || usedTemplate)
        {
            string message = showArmorNote ? "满甲刀锋伤害按无甲伤害的 39% 估算" : "";
            if (usedTemplate) message += (showArmorNote ? "     " : "") + "* 缺失项使用模板值";
            var note = Styled(ParameterText.Note, message);
            note.Margin = new Thickness(0, 8, 0, 0);
            panel.Children.Add(note);
        }

        Viewbox Hint(bool moving)
        {
            var hint = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            if (moving)
            {
                string lockKey = string.IsNullOrEmpty(moveShortcut) ? "右键" : moveShortcut;
                hint.Children.Add(Text($"按住拖动  ·  {lockKey} 锁定     ", 16, "#A4ED86", true));
            }
            hint.Children.Add(Styled(ParameterText.Hint, shortcut.Length > 0 ? "再次按下" : "右键托盘选择"));
            hint.Children.Add(new Border
            {
                Background = Brush("#A4ED86"), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 3, 12, 4),
                Margin = new Thickness(10, 0, 10, 0), Child = Text(shortcut.Length > 0 ? shortcut : "关闭地图参数", 18, "#102416", true)
            });
            if (shortcut.Length > 0) hint.Children.Add(Styled(ParameterText.Hint, "关闭地图参数"));
            return new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = hint };
        }

        if (style.Shows(ParameterField.CloseHint))
        {
            // Preserve the normal footer height when a long key combination shrinks the move hint.
            var closeHint = Hint(false);
            var hints = new Grid { Children = { closeHint } };
            if (moveShortcut is not null)
            {
                closeHint.Visibility = Visibility.Hidden;
                hints.Children.Add(Hint(true));
            }
            panel.Children.Add(new Border
            {
                Background = BackgroundBrush("#263A32"), CornerRadius = new CornerRadius(9), Padding = new Thickness(0, 10, 0, 10),
                Margin = new Thickness(0, panel.Children.Count > 0 ? 18 : 0, 0, 0), Child = hints
            });
        }
        var bodySize = Math.Max(style.Style(ParameterText.Label).Size!.Value, style.Style(ParameterText.Value).Size!.Value);
        var card = new Border
        {
            Width = Math.Max(600, 60 + bodySize * 31), Background = BackgroundBrush("#10161F"),
            BorderBrush = BackgroundBrush("#465569"), BorderThickness = new Thickness(1),
            LayoutTransform = new ScaleTransform(style.Scale, style.Scale),
            CornerRadius = new CornerRadius(16), Padding = new Thickness(24, 20, 24, 20), Child = panel,
            UseLayoutRounding = true, SnapsToDevicePixels = true
        };
        TextElement.SetFontFamily(card, FontCatalog.Resolve(style.FontFamily));
        // Keep the scaled bounds in the parent layout, including when rendering the preview to a bitmap.
        var layers = new Grid { Children = { card } };
        if (moveShortcut is not null)
        {
            layers.Children.Add(new Border
            {
                Background = Brush("#01000000"), BorderBrush = Brush("#A4ED86"), BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(16 * style.Scale)
            });
        }
        return layers;

        string Value(Func<MapParameters, string?> format)
        {
            if (format(result.Data) is { } value) return value;
            usedTemplate = true;
            return format(MapParameters.Template) + " *";
        }
        void Section(string name, ParameterItem[] items)
        {
            var fields = items.Where(item => style.Shows(item.Field)).ToArray();
            if (fields.Length == 0) return;
            double gap = panel.Children.Count == 0 ? 0 : 17;
            if (style.Shows(ParameterField.Sections))
            {
                var heading = Styled(ParameterText.Section, name);
                heading.Margin = new Thickness(0, gap, 0, 7);
                panel.Children.Add(heading);
                gap = 0;
            }
            var rows = new Grid { Margin = new Thickness(0, gap, 0, 0) };
            rows.ColumnDefinitions.Add(new ColumnDefinition());
            rows.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < fields.Length; i++)
            {
                var (field, label, format) = fields[i];
                // The infection rule needs a full row even after the other fields are filtered.
                int column = field == ParameterField.RandomInfection ? 0 : i % 2;
                if (column == 0) rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                int rowIndex = rows.RowDefinitions.Count - 1;
                var row = new DockPanel { Margin = new Thickness(14, 6 + style.RowSpacing / 2d, 14, 6 + style.RowSpacing / 2d) };
                var number = Styled(ParameterText.Value, Value(format));
                number.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(number, Dock.Right);
                row.Children.Add(number);
                row.Children.Add(Styled(ParameterText.Label, label));
                var cell = new Border
                {
                    Background = BackgroundBrush(rowIndex % 2 == 0 ? "#202B39" : "#1B2430"), Child = row,
                    BorderBrush = BackgroundBrush("#354150"), BorderThickness = new Thickness(column, 0, 0, 0)
                };
                Grid.SetRow(cell, rowIndex);
                Grid.SetColumn(cell, column);
                if (column == 0 && (i == fields.Length - 1 || fields[i + 1].Field == ParameterField.RandomInfection))
                    Grid.SetColumnSpan(cell, 2);
                rows.Children.Add(cell);
            }
            panel.Children.Add(rows);
        }
    }
}
