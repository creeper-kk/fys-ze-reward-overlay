using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using static FysZeRewardOverlay.PlayerField;

namespace FysZeRewardOverlay;

[JsonConverter(typeof(JsonStringEnumConverter<PlayerField>))]
public enum PlayerField
{
    Global, Label, Map, Mode, Scoreboard, MatchPhase, Round, RoundPhase, Bomb, Winner,
    Kills, Deaths, Assists, KD, KDA, Headshots, HeadshotRate, Score, Mvps,
    RoundKills, RoundHeadshots, RoundRate, RoundDamage,
    Name, Clan, Team, Activity, SteamId, Slot, Health, Armor, Helmet, DefuseKit, Money, Equipment,
    Flashed, Smoked, Burning, Weapon, WeaponType, WeaponState, Clip, Capacity, Reserve, Paint, Inventory, XpOverload
}

internal record PlayerItem(PlayerField Field, string Label, string Example, bool Common = false)
{
    internal bool Default => Field is Kills or Deaths or Assists or HeadshotRate or KD or KDA or Headshots or RoundKills;

    internal static readonly (string Title, PlayerItem[] Items)[] Groups =
    [
        ("本场战绩", [
            new(Kills, "击杀", "18", true), new(Deaths, "死亡", "12", true), new(Assists, "助攻", "6", true),
            new(HeadshotRate, "爆头率", "50%", true), new(KD, "K/D", "1.50", true), new(KDA, "KDA", "2.00"),
            new(Headshots, "爆头击杀", "9"), new(Mvps, "MVP", "3", true), new(Score, "得分", "45")
        ]),
        ("本回合", [
            new(RoundKills, "回合击杀", "2", true), new(RoundDamage, "回合伤害", "168", true),
            new(RoundHeadshots, "回合爆头击杀", "1"), new(RoundRate, "回合爆头率", "50%")
        ]),
        ("比赛信息", [
            new(Map, "地图", "de_mirage", true), new(Scoreboard, "比分 CT / T", "9 / 7", true),
            new(Mode, "模式", "竞技"), new(MatchPhase, "比赛阶段", "进行中"), new(Round, "回合", "17"),
            new(RoundPhase, "回合阶段", "进行中"), new(Bomb, "炸弹状态", "已安放"), new(Winner, "回合胜方", "CT")
        ]),
        ("本人状态", [
            new(Name, "昵称", "Player"), new(Clan, "战队标签", "FYS"), new(Team, "阵营", "CT"),
            new(Activity, "活动状态", "游戏中"), new(SteamId, "Steam ID", "7656119…"), new(Slot, "观察席位", "3"),
            new(Health, "生命值", "84"), new(Armor, "护甲", "91"), new(Helmet, "头盔", "有"),
            new(DefuseKit, "拆弹器", "有"), new(Money, "金钱", "$3750"), new(Equipment, "装备价值", "$5100"),
            new(Flashed, "闪光强度", "0"), new(Smoked, "烟雾强度", "0"), new(Burning, "燃烧强度", "0"),
            new(XpOverload, "经验过载", "0")
        ]),
        ("武器与弹药", [
            new(Weapon, "手持武器", "M4A1-S"), new(WeaponType, "武器类型", "步枪"), new(WeaponState, "武器状态", "使用中"),
            new(Clip, "弹匣余量", "15"), new(Capacity, "弹匣容量", "20"), new(Reserve, "备用弹药", "80"),
            new(Paint, "武器涂装", "default"), new(Inventory, "携带武器", "M4A1-S · USP-S · KNIFE · FLASHBANG ×2")
        ])
    ];
    internal static readonly PlayerItem[] All = Groups.SelectMany(g => g.Items).ToArray();
}

internal sealed record PlayerSnapshot(IReadOnlyDictionary<PlayerField, string> Values)
{
    internal static readonly PlayerSnapshot Sample = new(PlayerItem.All.ToDictionary(i => i.Field, i => i.Example));
    internal string this[PlayerField field] => Values.GetValueOrDefault(field, "—");
}

// Updated by the single GSI receiver. Each published snapshot owns its values.
internal sealed class PlayerStats
{
    private string? localId;
    private string? lastPhase;
    private int? lastKills, lastRound;
    private long totalKills, totalHs;
    private int currentKills, currentHs;

    internal static bool Supports(string map) => map.Length > 3 &&
        (map.StartsWith("de_", StringComparison.OrdinalIgnoreCase) || map.StartsWith("cs_", StringComparison.OrdinalIgnoreCase));

    private static JsonElement Get(JsonElement node, string key) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var value) ? value : default;

    private static string? Text(JsonElement node, string key)
    {
        var value = Get(node, key);
        if (value.ValueKind != JsonValueKind.String) return null;
        var text = value.GetString()!.Trim().Replace('\r', ' ').Replace('\n', ' ');
        return text.Length is > 0 and <= 128 ? text : null;
    }

    private static int? Number(JsonElement node, string key)
    {
        var value = Get(node, key);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) && n >= 0 ? n : null;
    }

    private static string? Flag(JsonElement node, string key) => Get(node, key).ValueKind switch
    {
        JsonValueKind.True => "有", JsonValueKind.False => "无", _ => null
    };

    private static string? Percent(long? hs, long? kills) => kills > 0 && hs >= 0 && hs <= kills
        ? (100d * hs.Value / kills.Value).ToString("0.#", CultureInfo.InvariantCulture) + "%" : null;

    internal PlayerSnapshot Read(JsonElement root, string mapName, bool local)
    {
        var values = new Dictionary<PlayerField, string> { [Map] = mapName };
        void Add(PlayerField field, object? value)
        {
            if (value is not null) values[field] = value.ToString()!;
        }
        var map = Get(root, "map");
        var round = Get(root, "round");
        var roundIndex = Number(map, "round");
        var phase = Text(map, "phase");
        Add(Mode, Translate(Text(map, "mode")));
        Add(MatchPhase, Translate(phase));
        Add(Round, (long?)roundIndex + 1);
        Add(RoundPhase, Translate(Text(round, "phase")));
        Add(Bomb, Translate(Text(round, "bomb")));
        Add(Winner, Text(round, "win_team"));
        if (Number(Get(map, "team_ct"), "score") is int ct && Number(Get(map, "team_t"), "score") is int t)
            Add(Scoreboard, $"{ct} / {t}");

        var player = local ? Get(root, "player") : default;
        var id = Text(player, "steamid");
        var stats = Get(player, "match_stats");
        var state = Get(player, "state");
        int? kills = Number(stats, "kills"), deaths = Number(stats, "deaths"), assists = Number(stats, "assists");
        int? rk = Number(state, "round_kills"), hs = Number(state, "round_killhs");
        if ((localId != null && id != null && localId != id) || kills < lastKills || roundIndex < lastRound ||
            (phase == "warmup" && lastPhase != "warmup") || (phase == "live" && lastPhase is "warmup" or "gameover"))
        {
            totalKills = totalHs = currentKills = currentHs = 0;
            lastKills = lastRound = null;
        }
        localId = id ?? localId;
        lastPhase = phase ?? lastPhase;
        if (player.ValueKind != JsonValueKind.Object) return new(values);

        Add(Kills, kills);
        Add(Deaths, deaths);
        Add(Assists, assists);
        Add(Score, Number(stats, "score"));
        Add(Mvps, Number(stats, "mvps"));
        if (kills.HasValue && deaths is int d)
        {
            Add(KD, (kills.Value / (double)Math.Max(1, d)).ToString("0.00", CultureInfo.InvariantCulture));
            if (assists.HasValue) Add(KDA, ((kills.Value + (double)assists.Value) / Math.Max(1, d)).ToString("0.00", CultureInfo.InvariantCulture));
        }
        Add(RoundKills, rk);
        Add(RoundHeadshots, hs);
        Add(RoundRate, Percent(hs, rk));
        Add(RoundDamage, Number(state, "round_totaldmg"));
        // The round index may advance before round_kills resets. Use the match total
        // at round start to avoid double counting a final kill or a repeated heartbeat.
        if (rk is int count && hs is int heads && heads <= count)
        {
            bool next = count < currentKills || (roundIndex > lastRound &&
                (!kills.HasValue || !lastKills.HasValue || kills - count > lastKills - currentKills));
            if (next) currentKills = currentHs = 0;
            totalKills += count - currentKills;
            totalHs += heads - currentHs;
            currentKills = count;
            currentHs = heads;
            lastKills = kills ?? lastKills;
            if (next || lastRound is null || count == 0) lastRound = roundIndex ?? lastRound;
            Add(Headshots, totalHs);
            Add(HeadshotRate, Percent(totalHs, totalKills));
        }
        if (Number(stats, "headshots") is int direct && direct <= kills)
        {
            Add(Headshots, direct);
            Add(HeadshotRate, Percent(direct, kills));
        }

        Add(Name, Text(player, "name"));
        Add(Clan, Text(player, "clan"));
        Add(Team, Text(player, "team"));
        Add(SteamId, id);
        Add(Slot, Number(player, "observer_slot"));
        Add(XpOverload, Number(player, "xpoverload"));
        Add(Activity, Translate(Text(player, "activity")));
        Add(Health, Number(state, "health"));
        Add(Armor, Number(state, "armor"));
        Add(Helmet, Flag(state, "helmet"));
        Add(DefuseKit, Flag(state, "defusekit"));
        if (Number(state, "money") is int money) Add(Money, "$" + money);
        if (Number(state, "equip_value") is int equipment) Add(Equipment, "$" + equipment);
        Add(Flashed, Number(state, "flashed"));
        Add(Smoked, Number(state, "smoked"));
        Add(Burning, Number(state, "burning"));

        var weapons = Get(player, "weapons");
        if (weapons.ValueKind == JsonValueKind.Object)
        {
            var inventory = new List<string>();
            foreach (var entry in weapons.EnumerateObject())
            {
                var w = entry.Value;
                if (Text(w, "name") is not string name) continue;
                string readable = name.Replace("weapon_", "").ToUpperInvariant() switch
                {
                    "M4A1_SILENCER" => "M4A1-S", "USP_SILENCER" => "USP-S", var other => other
                };
                var type = Text(w, "type");
                inventory.Add(type == "Grenade" && Number(w, "ammo_reserve") is int n && n > 1 ? $"{readable} ×{n}" : readable);
                if (Text(w, "state") is not ("active" or "reloading")) continue;
                Add(Weapon, readable);
                Add(WeaponType, Translate(type));
                Add(WeaponState, Translate(Text(w, "state")));
                Add(Clip, Number(w, "ammo_clip"));
                Add(Capacity, Number(w, "ammo_clip_max"));
                Add(Reserve, Number(w, "ammo_reserve"));
                Add(Paint, Text(w, "paintkit"));
            }
            if (inventory.Count > 0) Add(Inventory, string.Join(" · ", inventory));
        }
        return new(values);
    }

    private static string? Translate(string? value) => value switch
    {
        "competitive" => "竞技", "casual" => "休闲", "wingman" => "搭档", "deathmatch" => "死斗",
        "warmup" => "热身", "live" => "进行中", "gameover" => "已结束", "intermission" => "中场",
        "freezetime" => "冻结时间", "over" => "已结束", "planted" => "已安放", "exploded" => "已爆炸",
        "defused" => "已拆除", "playing" => "游戏中", "menu" => "菜单", "textinput" => "输入中",
        "active" => "使用中", "reloading" => "换弹中", "Rifle" => "步枪", "Pistol" => "手枪",
        "SniperRifle" => "狙击枪", "Knife" => "匕首", "Grenade" => "投掷物", "Shotgun" => "霰弹枪",
        "Machine Gun" => "机枪", "Submachine Gun" => "冲锋枪", _ => value
    };
}
