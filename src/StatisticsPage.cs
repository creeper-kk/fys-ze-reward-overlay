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
    private readonly TextBlock pointsTotal = Text("0", 28, "#55ADFF", true);
    private readonly TextBlock clearsTotal = Text("0", 28, "#EBEDF1", true);
    private readonly TextBlock killsTotal = Text("0", 28, "#A4ED86", true);
    private readonly TextBlock settlement = Text("暂无换图记录", 13, "#C7CBD2");
    private readonly TextBlock statsWarning = Text("", 12, "#FFCA73");
    private readonly TextBlock[,] cells = new TextBlock[7, 6];
    private readonly StackPanel detailsTable = new();
    private readonly StackPanel dailyTable = new();
    private RadioButton showRounds = null!;
    private ZeResult[] results = [];
    private int resultPage;

    private void AddStatisticsPage()
    {
        statisticsPageIndex = pages.Count;
        var panel = AddPage("统计信息", "\uE9D2");
        var summaries = new UniformGrid { Columns = 3, Margin = new Thickness(-5, 0, -5, 18) };
        void Summary(string label, TextBlock value)
        {
            var stack = new StackPanel();
            stack.Children.Add(Text(label, 13, "#C4C6CF"));
            value.Margin = new Thickness(0, 5, 0, 0);
            stack.Children.Add(value);
            summaries.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8), Background = Brush("#202023"),
                Padding = new Thickness(16, 12, 12, 12), Margin = new Thickness(5, 0, 5, 0), Child = stack
            });
        }
        Summary("僵尸逃跑 · 预计云点", pointsTotal);
        Summary("僵尸逃跑 · 计奖通关次数", clearsTotal);
        Summary("魔兽混战 · 击杀", killsTotal);
        Label(panel, "最近 7 天");
        panel.Children.Add(summaries);
        var showDaily = Option("每日统计", "StatisticsView");
        showRounds = Option("ZE 回合明细", "StatisticsView");
        panel.Children.Add(new WrapPanel { Children = { showDaily, showRounds }, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(dailyTable);
        panel.Children.Add(detailsTable);
        showDaily.Checked += (_, _) =>
        {
            dailyTable.Visibility = Visibility.Visible;
            detailsTable.Visibility = Visibility.Collapsed;
        };
        showRounds.Checked += (_, _) =>
        {
            dailyTable.Visibility = Visibility.Collapsed;
            detailsTable.Visibility = Visibility.Visible;
            ShowRoundPage(0);
        };
        showDaily.IsChecked = true;

        string[] titles = ["日期", "通关次数", "通关云点", "低保云点", "云点合计", "魔兽击杀"];
        for (int row = -1; row < 7; row++)
        {
            var line = new UniformGrid { Columns = titles.Length, Height = 36 };
            for (int col = 0; col < titles.Length; col++)
            {
                var text = Text(row < 0 ? titles[col] : "0", row < 0 ? 12 : 14,
                    row < 0 ? "#B3B6C0" : col == 4 ? "#55ADFF" : col == 5 ? "#A4ED86" : "#E5E6EB", row == 0);
                text.TextAlignment = col == 0 ? TextAlignment.Left : TextAlignment.Right;
                if (row >= 0) cells[row, col] = text;
                line.Children.Add(text);
            }
            dailyTable.Children.Add(new Border
            {
                Child = line, Padding = new Thickness(14, 0, 14, 0),
                Background = Brush(row < 0 ? "#28282B" : row % 2 == 0 ? "#1D1D20" : "#18181A")
            });
        }
        Label(panel, "最近一次 ZE 换图结算").Margin = new Thickness(0, 14, 0, 7);
        settlement.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(settlement);
        statsWarning.TextWrapping = TextWrapping.Wrap;
        statsWarning.Margin = new Thickness(0, 9, 0, 0);
        panel.Children.Add(statsWarning);
        Note(panel, "按本机日期统计，只记录工具运行期间的 GSI 数据。ze_ 结算时需由直播助手确认至少 24 人。CT 胜利且本人是存活的 CT 才计通关，僵尸胜利且本人在 T 阵营才计低保。中途加入从收到回合数据起计时。de_ 和 cs_ 只统计本人新增的击杀。");
        FillStatistics(Enumerable.Range(0, 7).Select(i => new DayStats(DateOnly.FromDateTime(DateTime.Today.AddDays(-i)))).ToArray());
    }

    private void ShowRoundPage(int index)
    {
        const int size = 6;
        int pageCount = Math.Max(1, (results.Length + size - 1) / size);
        resultPage = Math.Clamp(index, 0, pageCount - 1);
        detailsTable.Children.Clear();
        void Row(ZeResult? entry, int i, params string[] values)
        {
            var row = new Grid { MinHeight = 36 };
            int[] widths = [99, 0, 70, 70, 72, 48, 70, 54];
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
            Row(r, i, r.Ended.ToString("MM/dd HH:mm"), r.Map,
                r.Stage.HasValue ? $"第{r.Stage}关{(r.Inferred ? "*" : "")}" : "—", r.Result,
                r.DamageText, r.Players?.ToString() ?? "—", r.Duration, r.Points.ToString("N0"));
        }
        if (results.Length == 0) Note(detailsTable, "暂无 ZE 回合记录。接收 GSI 后，回合结束时会自动记录。");
        if (pageCount > 1)
        {
            var previous = Button("上一页", () => ShowRoundPage(resultPage - 1), false);
            var next = Button("下一页", () => ShowRoundPage(resultPage + 1), false);
            previous.IsEnabled = resultPage > 0;
            next.IsEnabled = resultPage + 1 < pageCount;
            detailsTable.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 8, 0, 0),
                Children = { previous, next, Text($"{resultPage + 1} / {pageCount}", 12, "#B3B6C0") }
            });
        }
        Note(detailsTable, "16k 表示估算伤害 16,000。* 表示比分推断的关卡，≥ 表示中途开始计时。鼠标悬停在记录上可查看未计入的原因。");
    }

    internal void PreviewRoundDetails()
    {
        SelectPage(statisticsPageIndex);
        showRounds.IsChecked = true;
    }

    internal void UpdateStatistics(GameStatistics statistics)
    {
        if (statsRevision == statistics.Revision && statsDate == statistics.Today) return;
        statsRevision = statistics.Revision;
        statsDate = statistics.Today;
        var week = statistics.Week();
        FillStatistics(week);
        results = statistics.RecentRounds();
        if (showRounds.IsChecked == true) ShowRoundPage(resultPage);
        settlement.Text = statistics.LastMap is { } last && last.Date >= week[^1].Date
            ? $"{last.Map}   ·   通关 {last.Passes:N0}   +   低保 {last.Minimum:N0}   =   预计 {last.Points:N0} 云点"
            : "暂无换图记录";
        int skipped = week.Sum(d => d.Unknown);
        statsWarning.Text = (skipped > 0 ? $"有 {skipped} 回合未能确认人数或奖励，未计入合计。请在直播助手中勾选人数、地图、区服和关卡。" : "") + statistics.Error;
        statsWarning.Visibility = statsWarning.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FillStatistics(DayStats[] week)
    {
        pointsTotal.Text = week.Sum(d => d.Points).ToString("N0");
        clearsTotal.Text = week.Sum(d => d.Clears).ToString("N0");
        killsTotal.Text = week.Sum(d => d.Kills).ToString("N0");
        for (int row = 0; row < week.Length; row++)
        {
            var day = week[row];
            cells[row, 0].Text = day.Date.ToString("MM/dd") + (row == 0 ? "  今天" : "");
            cells[row, 1].Text = day.Clears.ToString("N0");
            cells[row, 2].Text = day.Passes.ToString("N0");
            cells[row, 3].Text = day.Minimum.ToString("N0");
            cells[row, 4].Text = day.Points.ToString("N0");
            cells[row, 5].Text = day.Kills.ToString("N0");
        }
    }
}
