using System.Windows;
using System.Windows.Controls;
using FysZeRewardOverlay;

internal static class StatisticsTests
{
    internal static void Run(Action<bool, string> check, string directory)
    {
        VerifyRanges(check);
        var clock = new FakeTimeProvider();
        clock.Advance(new DateTimeOffset(new DateTime(2027, 1, 1, 9, 0, 0, DateTimeKind.Local)) - clock.GetUtcNow());
        var stats = new GameStatistics(directory, clock);
        var settings = new Settings { BroadcastPath = Path.Combine(directory, "stats-input.txt"), IsSvip = true };
        var reward = new Reward(4, 20000, 12, 24000, 0.6m, 0.5m);
        var info = new DisplayInfo(true, "ze_test", "", 1, reward, "", "") { ServerNumber = 1 };
        void Count(string number, string server = "①") => File.WriteAllText(settings.BroadcastPath,
            $"区服: 僵尸逃跑{server}\n人数： {number}\n地图: ze_test\n关卡: 1");
        GameFrame Frame(string phase, string? winner = null, string? team = "CT", int? health = 100) =>
            new("ze_test", 1, false, clock.GetTimestamp(), clock.GetLocalNow(), "live", 2, phase,
                winner, "local", team, health, 20, 0);
        MapSettlement? Push(GameFrame frame) => stats.Observe(frame, settings);
        void Start()
        {
            Push(Frame("freezetime"));
            Push(Frame("live"));
            stats.UseReward(info);
        }
        void End(string winner, string? team, int? health)
        {
            var end = Frame("over", winner, team, health) with { Round = 3 };
            Push(end);
            Push(end);
        }
        DayStats Today() => stats.DailyHistory()[0];
        Count("24 / 64");
        check(BroadcastReader.Read(settings.BroadcastPath).PlayerCount == 24 &&
            BroadcastReader.Parse("地图: ze_test\n人数: 90/64").PlayerCount is null &&
            BroadcastReader.Parse("地图: ze_test\n人数: 9/64\n人数: 60/64").PlayerCount is null,
            "population reads current players, rejects invalid and duplicate entries");
        Push(Frame("over", "CT"));
        check(Today().Points == 0, "connecting to a finished round does not award points");
        Push(Frame("live"));
        stats.UseReward(info);
        clock.Advance(TimeSpan.FromSeconds(110));
        check(stats.ForDisplay(info) is { TimeText: "≥01:50" } mid && mid.Minimum(0.6m) == 0 && mid.Minimum(null) is null,
            "mid-round timer floors minutes before multiplying, missing rate stays unknown");
        clock.Advance(TimeSpan.FromSeconds(490));
        Push(Frame("over", null, "T"));
        clock.Advance(TimeSpan.FromSeconds(60));
        End("T", "T", 0);
        check(stats.ForDisplay(info) is { Seconds: 600, MapPoints: 6, MinimumAwarded: true } final &&
            final.Minimum(reward.EconIntern) == 5 && Today() is { Minimum: 6, Passes: 0 },
            "T victory with local T and 24 players pays once at frozen time without SVIP, even at zero health");
        Start();
        check(stats.ForDisplay(info) is { TimeText: "00:00", MapPoints: 6 }, "new round resets timer and retains map points");
        clock.Advance(TimeSpan.FromMinutes(10));
        End("CT", "CT", 1);
        check(Today() is { Passes: 6, Minimum: 6, Points: 12, Clears: 1 },
            "surviving CT gets base plus damage and SVIP, never minimum, repeated over packets ignored");
        check(stats.RecentRounds() is [{ Map: "ze_test", Stage: 1, DamageText: "20k", Players: 24,
            Duration: "10:00", Points: 6, Result: "通关" }, { Result: "低保", Duration: "≥10:00", Points: 6 }],
            "details keep only one record per round, newest first, with map, stage, players, damage and time");
        foreach (var (winner, team, health) in new (string, string?, int?)[]
            { ("T","CT",100), ("T",null,null), ("CT","T",100), ("CT","CT",0), ("CT","CT",null), ("T","SPECTATOR",100) })
        {
            Start();
            clock.Advance(TimeSpan.FromMinutes(10));
            End(winner, team, health);
            check(Today().Points == 12 && stats.ForDisplay(info)?.MinimumAwarded == false,
                $"reject ineligible player on {winner} win, local team {team}, health {health}");
        }
        foreach (string team in new[] { "CT", "T" })
        {
            Count("24/64");
            Start();
            clock.Advance(TimeSpan.FromMinutes(10));
            Count("23/64");
            End(team, team, 100);
            check(Today().Points == 12, $"settlement re-reads population and rejects 23 players for {team}");
        }
        Count("24/64", "②");
        Start();
        End("CT", "CT", 50);
        Count("unknown");
        Start();
        End("T", "T", 100);
        check(Today() is { Points: 12, Unknown: 2 }, "mismatched server and missing population cannot grant rewards");
        check(stats.RecentRounds()[0] is { Players: null, Points: 0, Reason: "人数未知" } &&
            stats.RecentRounds()[2] is { Players: 23, Points: 0, Reason: "不足 24 人" },
            "insufficient and unknown population have separate explanations");
        var de = Frame("live") with { Map = "de_mirage", Server = null, Kills = 7 };
        var summary = Push(de);
        check(summary is { Map: "ze_test", Passes: 6, Minimum: 6, Points: 12 } && stats.ForDisplay(info) is null,
            "changing maps settles ZE once without double counting");
        Push(de with { Kills = 10 });
        Push(de with { Kills = 10 });
        Push(de with { Kills = null });
        Push(de with { Kills = 11 });
        Push(de with { Kills = 0 });
        Push(de with { Kills = 2 });
        Push(de with { Map = "cs_office", Kills = 0 });
        Push(de with { Map = "cs_office", Kills = 3 });
        Push(de with { Map = "kz_example", Kills = 20 });
        check(Today() is { Kills: 9, Points: 12 }, "de and cs count only new personal kills, tolerate duplicate, missing and reset scoreboards");
        stats = new GameStatistics(directory, clock);
        check(stats.RecentRounds().Length == 12 && stats.RecentRounds()[^1].DamageText == "20k" &&
            !File.ReadAllText(Path.Combine(directory, "statistics.json")).Contains("local"),
            "round records survive restart without storing account identifiers");
        check(Today().KillMinutes?.Values.Sum() == 9, "minute kill buckets survive restart");
        check(Today().Kills == 9 && stats.LastMap == summary && stats.DailyHistory().Length == 365,
            "annual local totals and last map survive restart");
        clock.Advance(TimeSpan.FromDays(6));
        check(stats.DailyHistory()[6].Points == 12 && Today().Points == 0, "local calendar week includes six days ago");
        clock.Advance(TimeSpan.FromDays(1));
        check(stats.DailyHistory()[7].Points == 12 && stats.RecentRounds().Length == 12, "retain the second week");
        var archived = VerifyRetention(directory, check);
        VerifyPage(stats, archived, check);
        clock.Advance(TimeSpan.FromDays(6));
        stats = new GameStatistics(directory, clock);
        check(stats.RecentRounds().Length == 12 && stats.LastMap == summary, "day fourteen includes details");
        clock.Advance(TimeSpan.FromDays(1));
        stats.CheckDate();
        check(stats.RecentRounds().Length == 0 && stats.LastMap == null && stats.DailyHistory()[14] is { Kills: 9, KillMinutes: null } &&
            !File.ReadAllText(Path.Combine(directory, "statistics.json")).Contains("ze_test"), "expire details on disk at midnight");
        clock.Advance(TimeSpan.FromDays(350));
        stats = new GameStatistics(directory, clock);
        check(stats.DailyHistory()[364].Points == 12, "oldest retained day survives restart");
        clock.Advance(TimeSpan.FromDays(1));
        stats = new GameStatistics(directory, clock);
        check(stats.DailyHistory().All(d => d.Points == 0 && d.Kills == 0) &&
            File.ReadAllText(Path.Combine(directory, "statistics.json")).Contains("\"Days\":[]"), "expire annual totals on startup");
        Count("24/64");
        Start();
        clock.Advance(TimeSpan.FromSeconds(119));
        Push(Frame("live") with { NewScope = true });
        stats.UseReward(info);
        clock.Advance(TimeSpan.FromSeconds(120));
        End("T", "T", 100);
        check(stats.RecentRounds() is [{ Points: 1, Duration: "≥02:00" }], "reconnection excludes the disconnected time");
        Start();
        stats.UseReward(info with { Stage = 2, Reward = null, Available = false });
        End("CT", "CT", 100);
        check(stats.RecentRounds()[0] is { Stage: 2, Points: 0, Reason: "奖励未知" },
            "a known stage without a reward must not reuse the previous stage");
        Push(Frame("live") with { MatchPhase = "warmup" });
        End("CT", "CT", 100);
        check(stats.RecentRounds().Length == 2, "ignore warmup rounds");
        File.WriteAllText(Path.Combine(directory, "statistics.json"), "damaged");
        var broken = new GameStatistics(directory, clock);
        de = de with { Timestamp = clock.GetTimestamp(), LocalTime = clock.GetLocalNow() };
        broken.Observe(de, settings);
        broken.Observe(de with { Kills = 9 }, settings);
        check(broken.Error.Length > 0 && broken.DailyHistory()[0].Kills == 2 &&
            File.ReadAllText(Path.Combine(directory, "statistics.json")) == "damaged",
            "an unreadable history is preserved while new results remain visible in memory");
    }

    private static void VerifyRanges(Action<bool, string> check)
    {
        var now = new DateTime(2027, 1, 2, 0, 2, 35);
        var midnight = now.Date;
        var (start, end) = new StatsRange(StatsRange.Rolling).Resolve(now);
        check(start == midnight.AddDays(-1).AddMinutes(3) && end == midnight.AddMinutes(2),
            "rolling range spans 1440 inclusive minute buckets across midnight");
        var follow = new StatsRange(0, midnight, midnight, true);
        check(follow.Resolve(now.AddMinutes(4)).End == end.AddMinutes(4), "follow advances the end minute");
        check(new StatsRange(0, end, start).Validate(now) != null &&
            new StatsRange(0, start.AddDays(-13), end).Validate(now) != null &&
            new StatsRange(0, midnight.AddDays(-14), end).Validate(now) == null,
            "validate order and restrict partial days to retained details");
        var day = new DayStats(DateOnly.FromDateTime(now), 12, 3, 7, 1, 0, new() { [1] = 2, [3] = 5 });
        var pass = new ZeResult(now, "ze_test", 1, false, "通关", null, 24, 100, false, 12, "");
        ZeResult[] rounds = [pass, pass with { Ended = midnight, Result = "低保", Points = 3 },
            pass with { Ended = midnight.AddMinutes(1), Points = 0, Reason = "人数未知" }];
        check(StatsRange.Slice(day, rounds, midnight.AddMinutes(1), end) is
            { Passes: 12, Minimum: 0, Clears: 1, Unknown: 1, Kills: 2 }, "include final minute and exclude earlier results");
        check(StatsRange.Slice(day with { KillMinutes = null }, rounds, midnight, midnight) is
            { Minimum: 3, Kills: -1 }, "old daily kills unavailable for partial day");
        check(StatsRange.Slice(day, [], midnight, midnight.AddMinutes(1439)) == day,
            "use full day totals without round details");
    }

    private static GameStatistics VerifyRetention(string directory, Action<bool, string> check)
    {
        var profile = Directory.CreateDirectory(Path.Combine(directory, "retention")).FullName;
        var path = Path.Combine(profile, "settings.json");
        File.WriteAllText(path, "{}");
        check(Settings.Load(profile).RoundRetentionDays == 14, "old profiles default to fourteen days");
        var settings = Settings.CreateDefault();
        settings.RoundRetentionDays = 0;
        settings.Save(profile);
        check(Settings.Load(profile).RoundRetentionDays == 0 && Settings.Import(path).RoundRetentionDays == 0,
            "permanent retention survives restart and import");
        var clock = new FakeTimeProvider();
        var now = clock.GetLocalNow().DateTime;
        var file = Path.Combine(profile, "statistics.json");
        var round = new ZeResult(now, "ze_recent", 1, false, "通关", null, 24, 120, false, 8, "");
        File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new
        {
            Days = new[] { new DayStats(DateOnly.FromDateTime(now.AddDays(-30)), 8) },
            Rounds = new[] { round with { Ended = now.AddDays(-400), Map = "ze_archived" },
                round with { Ended = now.AddDays(-30) }, round with { Ended = now.AddDays(-29) }, round }
        }));
        var archived = new GameStatistics(profile, clock, Settings.Load(profile).RoundRetentionDays);
        check(archived.RecentRounds().Length == 4 && archived.DailyHistory().Length == 365,
            "permanent retention includes rounds older than annual totals");
        var copy = new GameStatistics(profile, clock, 0);
        copy.SetRoundRetention(30);
        check(copy.RecentRounds().Length == 2 && copy.DailyHistory()[30].Points == 8,
            "changing retention trims rounds immediately without removing daily totals");
        copy = new GameStatistics(profile, clock, 30);
        check(copy.RecentRounds().Length == 2, "custom period applied before startup pruning");
        clock.Advance(TimeSpan.FromDays(1));
        copy.CheckDate();
        copy.SetRoundRetention(0);
        check(new GameStatistics(profile, clock, 0).RecentRounds().Length == 1,
            "midnight trims stored rounds and increasing retention does not restore deleted rounds");
        var partial = new StatsRange(0, now.Date.AddDays(-20).AddHours(1), now);
        check(partial.Validate(now, 14) != null && partial.Validate(now, 30) == null &&
            partial.Validate(now, 0) == null, "minute filtering follows configurable retention");
        return archived;
    }

    private static void VerifyPage(GameStatistics stats, GameStatistics archived, Action<bool, string> check)
    {
        static IEnumerable<DependencyObject> Children(DependencyObject parent)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                yield return child;
                foreach (var item in Children(child)) yield return item;
            }
        }

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var settings = Settings.CreateDefault();
                int saves = 0;
                var editor = new SettingsWindow(() => settings, (next, _) => { settings = next; saves++; return null; }, () => { }, () => { });
                editor.UpdateStatistics(stats);
                editor.PreviewRoundDetails();
                var root = (FrameworkElement)editor.Content;
                var size = new Size(930, 560);
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                bool Has(string value) => Children(root).OfType<TextBlock>().Any(t => t.Text == value);
                var tiles = Children(root).OfType<Border>().Where(b => b.Cursor == System.Windows.Input.Cursors.Hand).ToArray();
                check(tiles.Length >= 365 && tiles.Count(b => b.ActualWidth > 5) >= 365 && Has("ze_test"),
                    "annual heatmap and round details at minimum window width");
                int Highlighted() => Children(root).OfType<Border>().Count(b =>
                    b.Cursor == System.Windows.Input.Cursors.Hand && b.BorderThickness.Left > 0 && b.Opacity == 1);
                editor.ApplyRange(new StatsRange(7));
                check(!Has("ze_test"), "week filter hides older rounds");
                editor.SelectStatsDate(stats.Today.AddDays(-7), false);
                check(Has("ze_test") && Has("12"), "day selection updates totals and rounds");
                editor.SelectStatsDate(stats.Today.AddDays(-9), true);
                check(Has($"{stats.Today.AddDays(-9):yyyy-MM-dd} 至 {stats.Today.AddDays(-7):yyyy-MM-dd}") &&
                    Has("ze_test"), "reverse date range includes both endpoints");
                check(Highlighted() == 3, "reverse Shift selection outlines all three days, including December 31");
                editor.SelectStatsDate(stats.Today.AddDays(-9), false);
                check(!Has("ze_test") && Highlighted() == 0, "deselect restores previous range and removes outlines");
                editor.SelectStatsDate(new DateOnly(2026, 12, 30), false);
                editor.SelectStatsDate(new DateOnly(2027, 1, 1), true);
                check(Highlighted() == 3 && Has("ze_test"), "forward Shift selection outlines all days across New Year");
                editor.SelectStatsDate(new DateOnly(2027, 1, 5), true);
                check(Highlighted() == 7, "extending across a week outlines the entire range");
                editor.ApplyRange(new StatsRange(GameStatistics.SummaryDays));
                editor.UpdateStatistics(archived);
                check(Has("ze_archived"), "all rounds tab includes retained records older than a year");
                var config = Children(root).OfType<RadioButton>().Single(b =>
                    System.Windows.Automation.AutomationProperties.GetName(b) == "配置管理");
                config.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var input = Children(root).OfType<TextBox>().Single(b =>
                    System.Windows.Automation.AutomationProperties.GetName(b) == "ZE 回合明细保留天数");
                var save = Children(root).OfType<Button>().Single(b => Equals(b.Content, "保存设置"));
                check(input.Text == "14", "configuration management shows default retention");
                input.Text = "-1";
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(saves == 0, "block negative retention");
                input.Text = "0";
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(saves == 1 && settings.RoundRetentionDays == 0, "configuration management saves permanent retention");
                editor.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception("Statistics page failed", failure);
    }
}
