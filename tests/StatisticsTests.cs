using FysZeRewardOverlay;

internal static class StatisticsTests
{
    internal static void Run(Action<bool, string> check, string directory)
    {
        var clock = new FakeTimeProvider();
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
        DayStats Today() => stats.Week()[0];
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
        check(Today().Kills == 9 && stats.LastMap == summary && stats.Week().Length == 7,
            "weekly local totals and last map survive restart");
        clock.Advance(TimeSpan.FromDays(6));
        check(stats.Week()[6].Points == 12 && Today().Points == 0, "local calendar week includes six days ago");
        clock.Advance(TimeSpan.FromDays(1));
        check(stats.Week().All(d => d.Points == 0 && d.Kills == 0) && stats.RecentRounds().Length == 0, "exclude results seven days old");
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
        check(broken.Error.Length > 0 && broken.Week()[0].Kills == 2 &&
            File.ReadAllText(Path.Combine(directory, "statistics.json")) == "damaged",
            "an unreadable history is preserved while new results remain visible in memory");
    }
}
