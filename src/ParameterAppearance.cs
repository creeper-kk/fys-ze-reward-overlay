using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;

namespace FysZeRewardOverlay;

public enum ParameterText { Global, Heading, Map, Section, Label, Value, Note, Hint }

[Flags]
[JsonConverter(typeof(JsonStringEnumConverter<ParameterField>))]
public enum ParameterField
{
    None = 0, Heading = 1, Map = 2, Source = 4, Sections = 8, ArmorNote = 16,
    Knockback = 32, FallDamage = 64, Cash = 128, MotherRatio = 256, RandomInfection = 512,
    Hunter = 1024, Faster = 2048, Blader = 4096, ArmoredDamage = 8192, Deimos = 16384,
    Yaksha = 32768, Dancer = 65536, Farter = 131072, Cirrus = 262144, Smoker = 524288,
    CloseHint = 1 << 20, All = (1 << 21) - 1
}

internal sealed record ParameterItem(ParameterField Field, string Label, Func<MapParameters, string?> GetValue)
{
    internal string? Format(MapParameters parameters)
    {
        var raw = GetValue(parameters);
        if (!decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            return raw;

        // Only shorten floating-point noise near a simple decimal. Keep intentional trailing zeros.
        var rounded = decimal.Round(value, 6);
        return rounded != value && Math.Abs(value - rounded) <= value * 0.000000000000001m
            ? rounded.ToString("0.######", CultureInfo.InvariantCulture)
            : raw;
    }

    internal static readonly ParameterItem[] Basic =
    [
        new(ParameterField.Knockback, "全局击退", p => p.Knockback),
        new(ParameterField.FallDamage, "摔伤(地图可能有修改)", p => p.FallDamage),
        new(ParameterField.Cash, "伤害与金钱转化比", p => p.Cash),
        new(ParameterField.MotherRatio, "尸变比（几选一）", p => p.MotherRatio),
        new(ParameterField.RandomInfection, "随机尸变", p => p.RandomInfection switch
        {
            true => "是 · 纯随机", false => "否 · 按尸变指数从高到低选择母体", _ => null
        })
    ];

    internal static readonly ParameterItem[] Skills =
    [
        new(ParameterField.Hunter, "闪灵飞扑", p => p.Hunter),
        new(ParameterField.Faster, "加速 Boost", p => p.Faster),
        new(ParameterField.Blader, "刀锋伤害 · 无甲", p => p.Blader),
        new(ParameterField.ArmoredDamage, "刀锋伤害 · 满甲", p => p.ArmoredDamage is { } full ?
            "≈ " + full.ToString("0.##", CultureInfo.InvariantCulture) : null),
        new(ParameterField.Deimos, "煤气连锁数", p => p.Deimos),
        new(ParameterField.Yaksha, "反伤伤害", p => p.Yaksha),
        new(ParameterField.Dancer, "舞王移速", p => p.Dancer),
        new(ParameterField.Farter, "屁王回血", p => p.Farter),
        new(ParameterField.Cirrus, "长手距离", p => p.Cirrus),
        new(ParameterField.Smoker, "钩子距离", p => p.Smoker)
    ];
}

public sealed record ParameterAppearance
{
    public ParameterField HiddenFields { get; init; }
    internal bool Shows(ParameterField field) => (HiddenFields & field) == 0;
    public string FontFamily { get; init; } = FontCatalog.DefaultName;
    public double Scale { get; init; } = 1;
    public double BackgroundOpacity { get; init; } = 0.96;
    public int RowSpacing { get; init; }
    public Dictionary<ParameterText, OverlayTextStyle> Styles { get; init; } = new();

    internal static readonly IReadOnlyDictionary<ParameterText, string> Labels = new Dictionary<ParameterText, string>
    {
        [ParameterText.Heading] = "窗口标题", [ParameterText.Map] = "地图名称", [ParameterText.Section] = "分组标题",
        [ParameterText.Label] = "参数名称", [ParameterText.Value] = "参数数值", [ParameterText.Note] = "来源与说明",
        [ParameterText.Hint] = "关闭提示"
    };

    internal static OverlayTextStyle DefaultFor(ParameterText field) => field switch
    {
        ParameterText.Heading => new(15, "#A4ED86", 600),
        ParameterText.Map => new(24, "#F6F8FA", 600),
        ParameterText.Section => new(14, "#A4ED86", 600),
        ParameterText.Value => new(17, "#F6F8FA", 600),
        ParameterText.Note => new(13, "#B8C3D1", 400),
        ParameterText.Hint => new(16, "#F6F8FA", 600),
        _ => new(15, "#B8C3D1", 400)
    };

    internal OverlayTextStyle Style(ParameterText field) => Styles.GetValueOrDefault(field, new OverlayTextStyle())
        .WithFallback(Styles.GetValueOrDefault(ParameterText.Global, new OverlayTextStyle()))
        .WithFallback(DefaultFor(field));

    internal ParameterAppearance Validated() => this with
    {
        HiddenFields = HiddenFields & ParameterField.All,
        FontFamily = string.IsNullOrWhiteSpace(FontFamily) ? FontCatalog.DefaultName : FontFamily,
        Scale = Math.Clamp(Scale, Settings.MinScale, Settings.MaxScale),
        BackgroundOpacity = Math.Clamp(BackgroundOpacity, 0, 1),
        RowSpacing = Math.Clamp(RowSpacing, 0, Settings.MaxRowSpacing),
        Styles = (Styles ?? new()).Where(pair => Enum.IsDefined(pair.Key) && pair.Value is not null)
            .ToDictionary(pair => pair.Key, pair => pair.Value.Validated())
    };
}
