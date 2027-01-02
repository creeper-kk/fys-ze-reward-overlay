using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FysZeRewardOverlay;

internal sealed record GameFrame(string Map, int? Server, bool NewScope, long Timestamp, DateTimeOffset LocalTime,
    string? MatchPhase, int? Round, string? Phase, string? Winner, string? Account, string? Team, int? Health,
    int? Kills, int? Damage, int? CtScore = null);

internal sealed record RoundEstimate(int? Seconds, bool Partial, long MapPoints, bool? MinimumAwarded = null)
{
    internal string TimeText => Seconds is int s ? $"{(Partial ? "≥" : "")}{s / 60:00}:{s % 60:00}" : "—";
    internal long? Minimum(decimal? rate) => Seconds is int s && rate.HasValue
        ? (long)decimal.Floor(rate.Value * (s / 60)) : null;
}

internal sealed record DayStats(DateOnly Date, long Passes = 0, long Minimum = 0, long Kills = 0, int Clears = 0, int Unknown = 0,
    Dictionary<int, int>? KillMinutes = null)
{
    internal long Points => Passes + Minimum;
}

internal sealed record MapSettlement(string Map, DateOnly Date, long Passes, long Minimum)
{
    internal long Points => Passes + Minimum;
}

internal sealed record ZeResult(DateTime Ended, string Map, int? Stage, bool Inferred, string Result,
    long? Damage, int? Players, int Seconds, bool Partial, long Points, string Reason)
{
    internal string DamageText => Damage is long amount
        ? (amount / 1000m).ToString("0.###", CultureInfo.InvariantCulture) + "k" : "—";
    internal string Duration => new RoundEstimate(Seconds, Partial, 0).TimeText;
}

// All mutations run on the UI dispatcher, in GSI receive order.
internal sealed class GameStatistics
{
    internal const int RequiredPlayers = 24;
    private sealed record History(List<DayStats> Days, MapSettlement? LastMap, List<ZeResult>? Rounds);
    private static readonly JsonSerializerOptions HistoryOptions = new()
    {
        IgnoreReadOnlyProperties = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.BasicLatin,
            System.Text.Unicode.UnicodeRanges.CjkUnifiedIdeographs)
    };
    private readonly string path;
    private readonly TimeProvider clock;
    private readonly Dictionary<DateOnly, DayStats> days = new();
    private readonly List<ZeResult> rounds = new();
    private string map = "";
    private int? server, round, lastKills;
    private string? account;
    private long? started;
    private int? stoppedSeconds;
    private bool partial, sawStart, played, settled;
    private bool? minimumAwarded;
    private DisplayInfo? liveInfo;
    private int? kills, damage;
    private long passPoints, minimumPoints;
    private bool hasRounds;
    internal MapSettlement? LastMap { get; private set; }
    internal string Error { get; private set; } = "";
    internal int Revision { get; private set; }
    internal bool RoundStarted { get; private set; }
    internal DateTime Now => clock.GetLocalNow().DateTime;
    internal DateOnly Today => DateOnly.FromDateTime(Now);
    internal const int SummaryDays = 365;
    private const int OtherDetailDays = 14;
    internal int RoundRetentionDays { get; private set; }
    private DateOnly retentionDate;
    internal DayStats[] DailyHistory()
    {
        var today = Today;
        return Enumerable.Range(0, SummaryDays).Select(i => today.AddDays(-i))
            .Select(date => days.GetValueOrDefault(date) ?? new DayStats(date)).ToArray();
    }

    internal ZeResult[] RecentRounds()
    {
        var today = Today;
        return rounds.Where(r => Within(today, DateOnly.FromDateTime(r.Ended), RoundRetentionDays)).Reverse().ToArray();
    }

    internal GameStatistics(string directory, TimeProvider? clock = null, int roundRetentionDays = Settings.DefaultRoundRetentionDays)
    {
        this.clock = clock ?? TimeProvider.System;
        ArgumentOutOfRangeException.ThrowIfNegative(roundRetentionDays);
        RoundRetentionDays = roundRetentionDays;
        retentionDate = Today;
        path = Path.Combine(directory, "statistics.json");
        try
        {
            if (!File.Exists(path)) return;
            var history = JsonSerializer.Deserialize<History>(File.ReadAllText(path));
            if (history?.Days is null) throw new JsonException();
            foreach (var day in history.Days)
                if (day is not null && day.Passes >= 0 && day.Minimum >= 0 && day.Kills >= 0)
                    days[day.Date] = day;
            LastMap = history.LastMap;
            if (history.Rounds != null)
                rounds.AddRange(history.Rounds.Where(r => r != null));
            if (Prune(retentionDate)) Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Error = "无法读取原统计文件。本次仅在内存中记录。";
            readOnly = true;
        }
    }

    private readonly bool readOnly;
    private static bool Within(DateOnly today, DateOnly date, int limit) =>
        date <= today && (limit == 0 || today.DayNumber - date.DayNumber < limit);

    internal void SetRoundRetention(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        if (RoundRetentionDays == value) return;
        RoundRetentionDays = value;
        if (Prune(Today)) Save();
        else Revision++;
    }

    internal void CheckDate()
    {
        var today = Today;
        if (today != retentionDate && Prune(today)) Save();
    }

    private bool Prune(DateOnly today)
    {
        retentionDate = today;
        var expired = days.Keys.Where(d => !Within(today, d, SummaryDays)).ToArray();
        foreach (var date in expired) days.Remove(date);
        int trimmed = 0;
        foreach (var day in days.Values)
            if (day.KillMinutes != null && !Within(today, day.Date, OtherDetailDays))
            {
                days[day.Date] = day with { KillMinutes = null };
                trimmed++;
            }
        int removed = rounds.RemoveAll(r => !Within(today, DateOnly.FromDateTime(r.Ended), RoundRetentionDays));
        if (LastMap is { } last && !Within(today, last.Date, OtherDetailDays))
        {
            LastMap = null;
            return true;
        }
        return expired.Length + removed + trimmed > 0;
    }

    private void Save()
    {
        Revision++;
        var today = Today;
        if (today != retentionDate) Prune(today);
        if (readOnly) return;
        try
        {
            AtomicFile.Write(path, JsonSerializer.Serialize(new History(days.Values.ToList(), LastMap, rounds), HistoryOptions));
            Error = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = "统计文件保存失败，当前数据仅保留在内存中。";
        }
    }

    private void ResetRound(bool sawStart)
    {
        this.sawStart = sawStart;
        started = null;
        stoppedSeconds = kills = damage = null;
        partial = played = settled = false;
        minimumAwarded = null;
        liveInfo = null;
    }

    private RoundEstimate Estimate(long timestamp)
    {
        int? seconds = stoppedSeconds;
        if (seconds is null && started is long start)
            seconds = (int)Math.Max(0, clock.GetElapsedTime(start, timestamp).TotalSeconds);
        return new(seconds, partial, passPoints + minimumPoints, minimumAwarded);
    }

    private bool Matches(DisplayInfo info) => info.Map == map && info.Stage.HasValue &&
        (server is null || info.ServerNumber is null || server == info.ServerNumber);

    internal void UseReward(DisplayInfo info)
    {
        if (started.HasValue && !stoppedSeconds.HasValue && Matches(info) &&
            (info.Reward is not null || liveInfo?.Stage != info.Stage)) liveInfo = info;
    }

    internal RoundEstimate? ForDisplay(DisplayInfo info)
    {
        return Matches(info) ? Estimate(clock.GetTimestamp()) : null;
    }

    internal MapSettlement? Observe(GameFrame frame, Settings settings)
    {
        var date = DateOnly.FromDateTime(frame.LocalTime.DateTime);
        RoundStarted = false;
        MapSettlement? finished = null;
        if (frame.Map != map || frame.Server != server ||
            (frame.Account != null && account != null && account != frame.Account) ||
            (frame.MatchPhase == "warmup" && hasRounds))
        {
            if (hasRounds)
            {
                LastMap = finished = new(map, date, passPoints, minimumPoints);
                Save();
            }
            map = frame.Map;
            server = frame.Server;
            account = frame.Account;
            round = lastKills = null;
            passPoints = minimumPoints = 0;
            hasRounds = false;
            ResetRound(false);
        }
        else if (frame.NewScope)
        {
            // A heartbeat timeout invalidates the timer, but is not a map change.
            lastKills = round = null;
            ResetRound(false);
        }
        account ??= frame.Account;
        var day = days.GetValueOrDefault(date) ?? new DayStats(date);
        if (frame.MatchPhase == "warmup")
        {
            lastKills = null;
            ResetRound(false);
            return finished;
        }
        if (PlayerStats.Supports(map))
        {
            if (frame.Kills is int current)
            {
                if (lastKills is int previous && current > previous && !(frame.Round < round))
                {
                    var minutes = day.KillMinutes ?? new Dictionary<int, int>();
                    int minute = frame.LocalTime.Hour * 60 + frame.LocalTime.Minute;
                    minutes[minute] = minutes.GetValueOrDefault(minute) + current - previous;
                    days[date] = day with { Kills = day.Kills + current - previous, KillMinutes = minutes };
                    Save();
                }
                lastKills = current;
                round = frame.Round ?? round;
            }
            return finished;
        }
        if (!map.StartsWith("ze_", StringComparison.Ordinal)) return finished;

        // The round number and CT score may advance in the victory packet.
        // Keep the live reward and stop the clock on the first end packet.
        if (frame.Phase == "freezetime")
        {
            ResetRound(true);
            round = frame.Round;
        }
        else if (frame.Phase == "live" && frame.Winner is null)
        {
            if (stoppedSeconds.HasValue || (round.HasValue && frame.Round.HasValue && frame.Round != round))
                ResetRound(true);
            round = frame.Round ?? round;
            RoundStarted = started is null;
            started ??= frame.Timestamp;
            partial = !sawStart;
            if (frame.Team is "T" or "CT") played = true;
            kills = frame.Kills ?? kills;
            damage = frame.Damage ?? damage;
        }
        else if (started.HasValue && !settled && (frame.Phase == "over" || frame.Winner != null))
        {
            stoppedSeconds ??= Estimate(frame.Timestamp).Seconds;
            if (frame.Winner is not ("CT" or "T")) return finished;
            settled = true;
            minimumAwarded = false;
            if (!played && frame.Team is not ("T" or "CT")) return finished;
            Settle(frame, settings, day);
        }
        return finished;
    }

    private void Settle(GameFrame frame, Settings settings, DayStats day)
    {
        hasRounds = true;
        bool cleared = frame.Winner == "CT" && frame.Team == "CT" && frame.Health > 0;
        bool zombieWin = frame.Winner == "T" && frame.Team == "T";
        var text = BroadcastReader.Read(settings.BroadcastPath);
        int? count = text.Map == map && (server is null || text.ServerNumber is null || text.ServerNumber == server)
            ? text.PlayerCount : null;
        var reward = liveInfo?.Reward;
        long? totalDamage = settings.UseNativeDamage ? frame.Damage ?? damage : (frame.Kills ?? kills) * 1000L;
        long pass = 0, minimum = 0;
        string reason = "";
        if (!cleared && !zombieWin)
            reason = frame.Winner == "CT" ? "结算时未确认本人为存活 CT" : "结算时未确认本人在 T 阵营";
        else if (count < RequiredPlayers) reason = "不足 24 人";
        else if (count is null || reward is null || (zombieWin && reward.RankIntern is null))
        {
            reason = count is null ? "人数未知" : "奖励未知";
            day = day with { Unknown = day.Unknown + 1 };
        }
        else if (cleared)
        {
            long bonus = DamageProgress.FromDamage(totalDamage, reward.RankDamage)?.Bonus ?? 0;
            pass = reward.GetRankPasses(settings.IsSvip, bonus) + bonus;
            day = day with { Clears = day.Clears + 1 };
        }
        else
        {
            minimumAwarded = true;
            minimum = Estimate(frame.Timestamp).Minimum(reward.RankIntern) ?? 0;
        }
        passPoints += pass;
        minimumPoints += minimum;
        days[day.Date] = day with { Passes = day.Passes + pass, Minimum = day.Minimum + minimum };
        rounds.Add(new(frame.LocalTime.DateTime, map, liveInfo?.Stage, liveInfo?.StageInferred == true,
            cleared ? "通关" : minimumAwarded == true ? "低保" : "未获奖", totalDamage, count,
            stoppedSeconds.GetValueOrDefault(), partial, pass + minimum, reason));
        Save();
    }
}
