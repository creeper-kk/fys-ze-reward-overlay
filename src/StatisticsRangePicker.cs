using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using static FysZeRewardOverlay.OverlayWindow;

namespace FysZeRewardOverlay;

public sealed partial class SettingsWindow
{
    private static StackPanel IconLabel(string text, string glyph, bool leading = false)
    {
        var icon = Text(glyph, 14, "#DDE0E6");
        icon.FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets");
        icon.Margin = leading ? new Thickness(0, 0, 8, 0) : new Thickness(10, 0, 0, 0);
        var label = Text(text, 13, "#F0F0F2", true);
        return new StackPanel { Orientation = Orientation.Horizontal,
            Children = { leading ? icon : (UIElement)label, leading ? label : (UIElement)icon } };
    }

    private void OpenRangePicker()
    {
        if (history.Length == 0 || !rangeButton.IsEnabled) return;
        var body = new StackPanel { Width = 590 };
        var popup = new Popup
        {
            PlacementTarget = rangeButton, Placement = PlacementMode.Bottom, VerticalOffset = 5,
            AllowsTransparency = true, StaysOpen = false,
            Child = new Border
            {
                Child = body, Padding = new Thickness(14), Background = Brush("#2E2E33"),
                BorderBrush = Brush("#414148"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10)
            }
        };
        var quick = new StackPanel { Orientation = Orientation.Horizontal };
        body.Children.Add(quick);
        body.Children.Add(new Border { Background = Brush("#38383D"), Height = 1, Margin = new Thickness(0, 5, 0, 12) });
        var columns = new DockPanel();
        body.Children.Add(columns);
        var fields = new StackPanel { Width = 252, Margin = new Thickness(0, 0, 14, 0) };
        columns.Children.Add(fields);
        fields.Children.Add(Text("日期与时间", 13, "#C4C6CF"));
        var monthPanel = new StackPanel();
        columns.Children.Add(new Border { Child = monthPanel, Padding = new Thickness(8),
            Background = Brush("#232327"), CornerRadius = new CornerRadius(8) });
        var message = Text("", 12, "#FFCA73");
        message.TextWrapping = TextWrapping.Wrap;
        var live = new CheckBox { Style = (Style)FindResource("StatsFollow"), Content = "结束时间跟随当前时刻", Foreground = Brush("#E5E6EB"),
            Margin = new Thickness(0, 10, 0, 10) };
        var values = new DateTime[2];
        var dateButtons = new Button[2];
        var timeButtons = new Button[2];
        var cards = new Border[2];
        int active = 0;
        bool updating = false;
        int preset = anchor.HasValue ? StatsRange.Custom : filter.Days;
        var first = history[^1].Date.ToDateTime(TimeOnly.MinValue);
        var today = statsNow.Date;
        var month = today;

        void Set(int i, DateTime value)
        {
            values[i] = value;
            dateButtons[i].Content = IconLabel(value.ToString("yyyy'/'MM'/'dd"), "\uE787");
            timeButtons[i].Content = IconLabel(value.ToString("HH:mm"), "\uE823");
        }
        void FocusDate(int i)
        {
            if (updating || (i == 1 && live.IsChecked == true)) return;
            active = i;
            month = values[i];
            DrawMonth();
        }
        void Edited()
        {
            if (updating) return;
            preset = StatsRange.Custom;
            message.Text = "";
            foreach (RadioButton option in quick.Children) option.IsChecked = false;
            DrawMonth();
        }
        void Pick(DateTime day)
        {
            Set(active, day.Date.Add(values[active].TimeOfDay));
            if (active == 0 && live.IsChecked != true) active = 1;
            month = day;
            Edited();
        }
        void DrawMonth()
        {
            for (int i = 0; i < 2; i++)
                cards[i].BorderBrush = Brush(i == active ? "#F77B32" : "#414148");
            RenderMonth(monthPanel, month, day => { month = day; DrawMonth(); }, Pick);
        }

        void RenderMonth(StackPanel panel, DateTime shown, Action<DateTime> navigate, Action<DateTime> select)
        {
            panel.Children.Clear();
            var start = values[0].Date;
            var end = values[1].Date;
            var page = new DateTime(shown.Year, shown.Month, 1);
            var title = Text($"{page:yyyy年M月}", 13, "#F0F0F2", true);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            var previous = Button("‹", () => navigate(page.AddMonths(-1)), false);
            var next = Button("›", () => navigate(page.AddMonths(1)), false);
            DockPanel.SetDock(next, Dock.Right);
            previous.Margin = next.Margin = new Thickness(0);
            previous.Background = next.Background = Brush("Transparent");
            previous.IsEnabled = first < page;
            next.IsEnabled = page.AddMonths(1) <= today;
            panel.Children.Add(new DockPanel { Children = { previous, next, title } });
            var grid = new UniformGrid { Columns = 7, Rows = 7 };
            panel.Children.Add(grid);
            foreach (char weekday in "日一二三四五六")
            {
                var label = Text(weekday.ToString(), 12, "#B3B6C0");
                label.HorizontalAlignment = HorizontalAlignment.Center;
                grid.Children.Add(label);
            }
            var origin = page.AddDays(-(int)page.DayOfWeek);
            for (int i = 0; i < 42; i++)
            {
                var day = origin.AddDays(i);
                var button = Button(day.Day.ToString(), () => select(day), false);
                button.MinHeight = button.Height = 28;
                button.Padding = new Thickness(0);
                button.Margin = new Thickness(1);
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.IsEnabled = day >= first && day <= today;
                button.Background = Brush(day == start || day == end ? "#DA540D"
                    : day > start && day < end ? "#343439" : "Transparent");
                if (day.Month != page.Month && day != start && day != end) button.Foreground = Brush("#959BA6");
                grid.Children.Add(button);
            }
        }

        void OpenField(int index, bool time)
        {
            FocusDate(index);
            var picker = new Popup
            {
                PlacementTarget = time ? timeButtons[index] : dateButtons[index],
                Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true
            };
            var content = new StackPanel();
            picker.Child = new Border { Child = content, Background = Brush("#232327"), Padding = new Thickness(6),
                CornerRadius = new CornerRadius(8), BorderBrush = Brush("#48484E"), BorderThickness = new Thickness(1) };
            if (time)
            {
                content.Orientation = Orientation.Horizontal;
                void AddColumn(int count, int initial)
                {
                    var list = new StackPanel();
                    var viewer = new ScrollViewer { Content = list, Width = 68, Height = 216,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    content.Children.Add(viewer);
                    Button? selected = null;
                    for (int n = 0; n < count; n++)
                    {
                        int part = n;
                        var button = Button(n.ToString("00"), null, false);
                        button.Margin = new Thickness(0);
                        button.Width = 50;
                        button.MinHeight = button.Height = 32;
                        button.Padding = new Thickness(0);
                        if (initial == n) { selected = button; button.Background = Brush("#DA540D"); }
                        button.Click += (_, _) =>
                        {
                            if (selected != null) selected.Background = Brush("#252527");
                            selected = button;
                            button.Background = Brush("#DA540D");
                            var old = values[index];
                            Set(index, old.Date.AddHours(count == 24 ? part : old.Hour).AddMinutes(count == 60 ? part : old.Minute));
                            Edited();
                        };
                        list.Children.Add(button);
                    }
                    viewer.Loaded += (_, _) => viewer.ScrollToVerticalOffset(Math.Max(0, initial * 32 - 90));
                }
                AddColumn(24, values[index].Hour);
                AddColumn(60, values[index].Minute);
            }
            else
            {
                content.Width = 260;
                void Show(DateTime page) => RenderMonth(content, page, Show, day =>
                {
                    picker.IsOpen = false;
                    Pick(day);
                });
                Show(values[index]);
            }
            void ClosePicker(object? sender, EventArgs args) => picker.IsOpen = false;
            popup.Closed += ClosePicker;
            picker.Closed += (_, _) => popup.Closed -= ClosePicker;
            picker.IsOpen = true;
        }

        for (int i = 0; i < 2; i++)
        {
            int index = i;
            Button Field(bool time)
            {
                var button = Button("", () => OpenField(index, time), false);
                button.Background = Brush("Transparent");
                button.Padding = new Thickness(2, 0, 2, 0);
                button.Margin = new Thickness(time ? 14 : 0, 0, 0, 0);
                button.MinHeight = 28;
                return button;
            }
            dateButtons[i] = Field(false);
            timeButtons[i] = Field(true);
            var row = new UniformGrid { Columns = 2, Margin = new Thickness(0, 4, 0, 0),
                Children = { dateButtons[i], timeButtons[i] } };
            var card = cards[i] = new Border
            {
                Padding = new Thickness(10, 7, 8, 6), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1.5),
                Background = Brush("#2E2E33"), Margin = new Thickness(0, 7, 0, 0),
                Child = new StackPanel { Children = { Text(i == 0 ? "开始时间" : "结束时间", 12, "#C4C6CF"), row } }
            };
            card.PreviewMouseDown += (_, _) => FocusDate(index);
            fields.Children.Add(card);
        }
        fields.Children.Add(live);
        fields.Children.Add(message);
        void Follow()
        {
            bool follow = live.IsChecked == true;
            cards[1].IsEnabled = !follow;
            cards[1].Opacity = follow ? .65 : 1;
            if (updating) return;
            if (follow)
            {
                active = 0;
                updating = true;
                Set(1, statsNow);
                updating = false;
            }
            Edited();
        }
        live.Checked += (_, _) => Follow();
        live.Unchecked += (_, _) => Follow();
        void Load(StatsRange range)
        {
            updating = true;
            preset = range.Days;
            var (a, b) = range.Resolve(statsNow);
            Set(0, a);
            Set(1, b);
            live.IsChecked = range.Follow || preset == StatsRange.Rolling;
            message.Text = "";
            updating = false;
            FocusDate(0);
        }
        foreach (var (length, label) in StatsRange.Presets)
        {
            var option = Option(label, "StatsQuick");
            option.IsChecked = preset == length;
            option.Checked += (_, _) => Load(new StatsRange(length));
            quick.Children.Add(option);
        }
        void Confirm()
        {
            var range = preset == StatsRange.Custom
                ? new StatsRange(0, values[0], values[1], live.IsChecked == true)
                : new StatsRange(preset);
            if (range.Validate(statsNow, detailDays) is { } error) { message.Text = error; return; }
            popup.IsOpen = false;
            ApplyRange(range);
        }
        var cancel = Button("取消", () => popup.IsOpen = false, false);
        var apply = Button("确定", Confirm, true);
        cancel.HorizontalAlignment = apply.HorizontalAlignment = HorizontalAlignment.Stretch;
        cancel.Background = Brush("Transparent");
        apply.Background = Brush("#DA540D");
        apply.Margin = new Thickness(0);
        fields.Children.Add(new UniformGrid { Columns = 2, Children = { cancel, apply } });
        Load(anchor.HasValue ? new StatsRange(0, selectedDays[^1].Date.ToDateTime(TimeOnly.MinValue),
            selectedDays[0].Date.ToDateTime(new TimeOnly(23, 59))) : filter);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (today != statsNow.Date) { popup.IsOpen = false; return; }
            if (live.IsChecked != true || values[1] == statsNow) return;
            updating = true;
            Set(1, statsNow);
            if (preset == StatsRange.Rolling) Set(0, new StatsRange(preset).Resolve(statsNow).Start);
            updating = false;
            DrawMonth();
        };
        body.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; }
        };
        popup.Closed += (_, _) => { timer.Stop(); rangeButton.IsEnabled = true; };
        rangeButton.IsEnabled = false;
        popup.IsOpen = true;
        body.Focusable = true;
        body.Focus();
        timer.Start();
    }
}
