using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using static FysZeRewardOverlay.OverlayWindow;

namespace FysZeRewardOverlay;

public sealed partial class SettingsWindow
{
    private int statisticsPageIndex;
    private int statsRevision = -1;
    private DateOnly statsDate;
    private readonly TextBlock pointsTotal = Text("0", 24, "#55ADFF", true);
    private readonly TextBlock clearsTotal = Text("0", 24, "#EBEDF1", true);
    private readonly TextBlock killsTotal = Text("0", 24, "#A4ED86", true);
    private readonly TextBlock settlement = Text("暂无换图记录", 13, "#C7CBD2");
    private readonly TextBlock statsWarning = Text("", 12, "#FFCA73");
    private readonly TextBlock passTotal = Text("0", 24, "#EBEDF1", true);
    private readonly TextBlock minimumTotal = Text("0", 24, "#EBEDF1", true);
    private readonly TextBlock rangeCaption = Text("", 13, "#C4C6CF");
    private readonly Grid calendar = new() { Height = 143, Margin = new Thickness(0, 4, 0, 4) };
    private readonly StackPanel pager = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly StackPanel detailsTable = new();
    private readonly StackPanel dailyTable = new();
    private Button rangeButton = null!;
    private DateTime statsNow;
    private int detailDays = Settings.DefaultRoundRetentionDays;
    private RadioButton showRounds = null!;
    private DayStats[] history = [], selectedDays = [];
    private ZeResult[] recent = [], results = [];
    private StatsRange filter = new(GameStatistics.SummaryDays);
    private DateOnly? anchor, endpoint;
    private int resultPage, dailyPage;
    private string statsError = "";
    private static readonly string[] HeatColors = ["#161D24", "#0C4657", "#0C7490", "#39AAC4", "#ADDCE6"];

    private void AddStatisticsPage()
    {
        statisticsPageIndex = pages.Count;
        var panel = AddPage("统计信息", "\uE9D2");
        var filters = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        rangeButton = Button("全部", OpenRangePicker, false);
        filters.Children.Add(rangeButton);
        rangeCaption.HorizontalAlignment = HorizontalAlignment.Right;
        filters.Children.Add(rangeCaption);
        panel.Children.Add(filters);

        var card = new StackPanel();
        panel.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(9), Background = Brush("#202023"),
            BorderBrush = Brush("#34363D"), BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 12, 16, 10), Margin = new Thickness(0, 0, 0, 16), Child = card
        });
        var summaries = new UniformGrid { Columns = 5 };
        void Summary(string label, TextBlock value)
        {
            summaries.Children.Add(new StackPanel { Children = { Text(label, 13, "#C4C6CF"), value } });
        }
        Summary("预计云点", pointsTotal);
        Summary("通关云点", passTotal);
        Summary("低保云点", minimumTotal);
        Summary("计奖通关次数", clearsTotal);
        Summary("魔兽混战击杀", killsTotal);
        card.Children.Add(summaries);
        card.Children.Add(new Border { Height = 1, Background = Brush("#37383E"), Margin = new Thickness(0, 10, 0, 10) });
        var header = new DockPanel();
        header.Children.Add(Text("云点热力图", 14, "#EBEDF1", true));
        var hint = Text("近一年  ·  点击选日期，按住 Shift 连选，再次点击取消", 12, "#B3B6C0");
        hint.HorizontalAlignment = HorizontalAlignment.Right;
        header.Children.Add(hint);
        card.Children.Add(header);
        card.Children.Add(calendar);
        var legend = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        legend.Children.Add(Text("少 ", 11, "#B3B6C0"));
        foreach (string color in HeatColors)
            legend.Children.Add(new Border { Background = Brush(color), Width = 11, Height = 11,
                CornerRadius = new CornerRadius(2), Margin = new Thickness(2) });
        legend.Children.Add(Text(" 多", 11, "#B3B6C0"));
        card.Children.Add(legend);

        var showDaily = Option("每日统计", "StatisticsView");
        showRounds = Option("ZE 回合明细", "StatisticsView");
        panel.Children.Add(new DockPanel { Children = { showDaily, showRounds, pager }, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(dailyTable);
        panel.Children.Add(detailsTable);
        showDaily.Checked += (_, _) =>
        {
            dailyTable.Visibility = Visibility.Visible;
            detailsTable.Visibility = Visibility.Collapsed;
            ShowDailyPage(0);
        };
        showRounds.Checked += (_, _) =>
        {
            dailyTable.Visibility = Visibility.Collapsed;
            detailsTable.Visibility = Visibility.Visible;
            ShowRoundPage(0);
        };
        showDaily.IsChecked = true;

        Label(panel, "最近一次 ZE 换图结算").Margin = new Thickness(0, 14, 0, 7);
        settlement.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(settlement);
        statsWarning.TextWrapping = TextWrapping.Wrap;
        statsWarning.Margin = new Thickness(0, 9, 0, 0);
        panel.Children.Add(statsWarning);
        Note(panel, "按本机日期统计，只记录工具运行期间的 GSI 数据。ze_ 结算时需由直播助手确认至少 24 人。CT 胜利且本人是存活的 CT 才计通关，僵尸胜利且本人在 T 阵营才计低保。中途加入从收到回合数据起计时。de_ 和 cs_ 只统计本人新增的击杀。");
    }

    private void DrawCalendar()
    {
        calendar.Children.Clear();
        calendar.ColumnDefinitions.Clear();
        calendar.RowDefinitions.Clear();
        calendar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        for (int i = 0; i < 53; i++) calendar.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 8; i++) calendar.RowDefinitions.Add(new RowDefinition());
        void Place(UIElement item, int x, int y, int span = 1)
        {
            Grid.SetColumn(item, x);
            Grid.SetColumnSpan(item, span);
            Grid.SetRow(item, y);
            calendar.Children.Add(item);
        }
        for (int i = 0; i < 4; i++) Place(Text("周" + "一三五日"[i], 11, "#B3B6C0"), 0, 1 + i * 2);
        int offset = ((int)history[^1].Date.DayOfWeek + 6) % 7;
        long max = history.Max(d => d.Points);
        var colors = HeatColors.Select(Brush).ToArray();
        var outline = Brush("#FF9138");
        for (int i = 0; i < history.Length; i++)
        {
            int index = history.Length - i - 1;
            var day = history[index];
            var date = day.Date;
            int x = (offset + i) / 7 + 1, y = (offset + i) % 7 + 1;
            if (date.Day == 1 || (i == 0 && date.AddDays(20).Month == date.Month))
            {
                var month = Text($"{date.Month}月", 11, "#B3B6C0");
                if (x > 51) month.HorizontalAlignment = HorizontalAlignment.Right;
                Place(month, Math.Min(x, 51), 0, 3);
            }
            int level = day.Points <= 0 ? 0 : (int)Math.Ceiling(4 * Math.Sqrt((double)day.Points / max));
            bool selected = anchor.HasValue && date >= selectedDays[^1].Date && date <= selectedDays[0].Date;
            var tile = new Border
            {
                Background = colors[level], CornerRadius = new CornerRadius(3), Margin = new Thickness(1.2),
                BorderBrush = outline, BorderThickness = new Thickness(selected ? 2 : 0),
                Opacity = anchor.HasValue && !selected ? .42 : 1,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            tile.ToolTip = "";
            tile.ToolTipOpening += (_, _) =>
            {
                var current = history[index];
                tile.ToolTip = $"{date:yyyy-MM-dd}   ·   {current.Points:N0} 云点\n通关 {current.Passes:N0}   低保 {current.Minimum:N0}\n计奖通关 {current.Clears:N0} 次   魔兽击杀 {current.Kills:N0}";
            };
            ToolTipService.SetInitialShowDelay(tile, 100);
            tile.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                SelectStatsDate(date, System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift));
            };
            Place(tile, x, y);
        }
    }

    internal void SelectStatsDate(DateOnly date, bool extend)
    {
        if (anchor.HasValue && extend) endpoint = date;
        else if (date == anchor || date == endpoint)
        {
            ApplyRange(filter);
            return;
        }
        else anchor = endpoint = date;

        RefreshStats(true);
    }

    private void ShowDailyPage(int index)
    {
        const int size = 7;
        int pages = Math.Max(1, (selectedDays.Length + size - 1) / size);
        dailyPage = Math.Clamp(index, 0, pages - 1);
        dailyTable.Children.Clear();
        void Row(bool header, int indexInPage, params string[] values)
        {
            var line = new UniformGrid { Columns = values.Length, Height = 32 };
            for (int col = 0; col < values.Length; col++)
            {
                var text = Text(values[col], header ? 12 : 14,
                    header ? "#B3B6C0" : col == 4 ? "#55ADFF" : col == 5 ? "#A4ED86" : "#E5E6EB");
                text.TextAlignment = col == 0 ? TextAlignment.Left : TextAlignment.Right;
                line.Children.Add(text);
            }
            dailyTable.Children.Add(new Border
            {
                Child = line, Padding = new Thickness(14, 0, 14, 0),
                Background = Brush(header ? "#28282B" : indexInPage % 2 == 0 ? "#1D1D20" : "#18181A")
            });
        }
        Row(true, 0, "日期", "通关次数", "通关云点", "低保云点", "云点合计", "魔兽击杀");
        int row = 0;
        foreach (var day in selectedDays.Skip(dailyPage * size).Take(size))
            Row(false, row++, day.Date == statsDate ? $"{day.Date:MM/dd}  今天" : day.Date.ToString("yyyy-MM-dd"),
                $"{day.Clears:N0}", $"{day.Passes:N0}", $"{day.Minimum:N0}", $"{day.Points:N0}", day.Kills < 0 ? "—" : $"{day.Kills:N0}");
        ShowPager(dailyPage, pages, ShowDailyPage);
    }

    private void ShowPager(int page, int count, Action<int> select)
    {
        pager.Children.Clear();
        if (count <= 1) return;
        var previous = Button("上一页", () => select(page - 1), false);
        var next = Button("下一页", () => select(page + 1), false);
        previous.IsEnabled = page > 0;
        next.IsEnabled = page + 1 < count;
        pager.Children.Add(previous);
        pager.Children.Add(next);
        pager.Children.Add(Text($"{page + 1} | {count}", 12, "#B3B6C0"));
    }

    private void ShowRoundPage(int index)
    {
        const int size = 6;
        int pageCount = Math.Max(1, (results.Length + size - 1) / size);
        resultPage = Math.Clamp(index, 0, pageCount - 1);
        detailsTable.Children.Clear();
        bool multiYear = results.Length > 0 && results[^1].Ended.Year != statsDate.Year;
        if (results.Length > 0 && DateOnly.FromDateTime(results[^1].Ended) < history[^1].Date)
            Note(detailsTable, "明细包含一年前的记录，顶部汇总和热力图仅显示近一年。");
        void Row(ZeResult? entry, int i, params string[] values)
        {
            var row = new Grid { MinHeight = 36 };
            int[] widths = [multiYear ? 130 : 99, 0, 70, 70, 72, 48, 70, 54];
            for (int col = 0; col < widths.Length; col++)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = widths[col] == 0
                    ? new GridLength(1, GridUnitType.Star) : new GridLength(widths[col]) });
                var text = Text(values[col], entry is null ? 12 : 13,
                    entry is null ? "#B3B6C0" : col == 7 ? "#55ADFF" : col == 3 && entry.Points > 0 ? "#A4ED86" : "#E5E6EB");
                text.TextAlignment = col < 2 ? TextAlignment.Left : TextAlignment.Right;
                if (col == 1) text.ToolTip = text.Text;
                Grid.SetColumn(text, col);
                row.Children.Add(text);
            }
            detailsTable.Children.Add(new Border
            {
                Child = row, Padding = new Thickness(12, 0, 12, 0),
                ToolTip = entry?.Reason is { Length: > 0 } reason ? reason : null,
                Background = Brush(entry is null ? "#28282B" : i % 2 == 0 ? "#1D1D20" : "#18181A")
            });
        }
        Row(null, -1, "结算时间", "游玩地图", "关卡", "结果", "估算伤害", "人数", "耗时", "云点");
        for (int i = resultPage * size; i < Math.Min(results.Length, (resultPage + 1) * size); i++)
        {
            var r = results[i];
            Row(r, i, r.Ended.ToString(multiYear ? "yyyy/MM/dd HH:mm" : "MM/dd HH:mm"), r.Map,
                r.Stage.HasValue ? $"第{r.Stage}关{(r.Inferred ? "*" : "")}" : "—", r.Result,
                r.DamageText, r.Players?.ToString() ?? "—", r.Duration, r.Points.ToString("N0"));
        }
        if (results.Length == 0) Note(detailsTable, "所选日期内没有可查看的记录。");
        ShowPager(resultPage, pageCount, ShowRoundPage);
        Note(detailsTable, "16k 表示估算伤害 16,000。* 表示比分推断的关卡，≥ 表示中途开始计时。鼠标悬停在记录上可查看未计入的原因。");
    }

    internal void PreviewRoundDetails()
    {
        SelectPage(statisticsPageIndex);
        showRounds.IsChecked = true;
    }

    internal void UpdateStatistics(GameStatistics statistics)
    {
        var now = StatsRange.Minute(statistics.Now);
        if (statsRevision == statistics.Revision && statsDate == statistics.Today)
        {
            if (now == statsNow) return;
            statsNow = now;
            if (!anchor.HasValue && (filter.Follow || filter.Days == StatsRange.Rolling)) RefreshStats(false, false);
            return;
        }
        statsNow = now;
        detailDays = statistics.RoundRetentionDays;
        showRounds.Content = detailDays == 0 ? "ZE 回合明细 · 永久" : $"ZE 回合明细 · 近 {detailDays} 天";
        statsRevision = statistics.Revision;
        statsDate = statistics.Today;
        var updated = statistics.DailyHistory();
        bool redraw = history.Length == 0 || history[0].Date != updated[0].Date ||
            history.Where((day, i) => day.Points != updated[i].Points).Any();
        history = updated;
        recent = statistics.RecentRounds();
        statsError = statistics.Error;
        settlement.Text = statistics.LastMap is { } last
            ? $"{last.Date:MM/dd}   {last.Map}   ·   通关 {last.Passes:N0}   +   低保 {last.Minimum:N0}   =   预计 {last.Points:N0} 云点"
            : "暂无换图记录";
        if (filter.Validate(statsNow, detailDays) != null) filter = new(GameStatistics.SummaryDays);
        if (anchor < history[^1].Date || endpoint < history[^1].Date || anchor > statsDate || endpoint > statsDate)
            ApplyRange(filter);
        else RefreshStats(false, redraw);
    }

    internal void ApplyRange(StatsRange range)
    {
        filter = range;
        anchor = endpoint = null;
        RefreshStats(true);
    }

    private void RefreshStats(bool reset, bool redraw = true)
    {
        if (history.Length == 0) return;
        var (from, to) = filter.Resolve(statsNow);
        if (anchor is { } a && endpoint is { } b)
        {
            from = (a < b ? a : b).ToDateTime(TimeOnly.MinValue);
            to = (a > b ? a : b).ToDateTime(new TimeOnly(23, 59));
        }
        var start = DateOnly.FromDateTime(from);
        var end = DateOnly.FromDateTime(to);
        string label = anchor.HasValue ? "自定义" : filter.Label;
        rangeButton.Content = IconLabel(label + "   ⌄", "\uE787", true);
        System.Windows.Automation.AutomationProperties.SetName(rangeButton, "时间筛选 " + label);
        bool timed = from != from.Date || to.TimeOfDay != new TimeSpan(23, 59, 0);
        rangeCaption.Text = timed ? $"{from:yyyy-MM-dd HH:mm} 至 {to:yyyy-MM-dd HH:mm}"
            : start == end ? $"{start:yyyy-MM-dd}" : $"{start:yyyy-MM-dd} 至 {end:yyyy-MM-dd}";
        results = !anchor.HasValue && filter.Days == GameStatistics.SummaryDays
            ? recent
            : recent.Where(r => r.Ended >= from && r.Ended < to.AddMinutes(1)).ToArray();
        selectedDays = history.Where(d => d.Date >= start && d.Date <= end)
            .Select(d => StatsRange.Slice(d, results, from, to)).ToArray();
        pointsTotal.Text = selectedDays.Sum(d => d.Points).ToString("N0");
        passTotal.Text = selectedDays.Sum(d => d.Passes).ToString("N0");
        minimumTotal.Text = selectedDays.Sum(d => d.Minimum).ToString("N0");
        clearsTotal.Text = selectedDays.Sum(d => d.Clears).ToString("N0");
        bool missingKills = selectedDays.Any(d => d.Kills < 0);
        killsTotal.ToolTip = missingKills ? "缺少该时段的分钟击杀记录，无法按分钟统计" : null;
        killsTotal.Text = missingKills ? "—" : selectedDays.Sum(d => d.Kills).ToString("N0");
        int skipped = selectedDays.Sum(d => d.Unknown);
        statsWarning.Text = (skipped > 0 ? $"有 {skipped} 回合未能确认人数或奖励，未计入合计。请在直播助手中勾选人数、地图、区服和关卡。" : "") + statsError;
        statsWarning.Visibility = statsWarning.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (redraw) DrawCalendar();
        if (showRounds.IsChecked == true) ShowRoundPage(reset ? 0 : resultPage);
        else ShowDailyPage(reset ? 0 : dailyPage);
    }
}
