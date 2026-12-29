using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FysZeRewardOverlay;

internal sealed record MapParameters(
    string? Knockback, string? FallDamage, bool? RandomInfection, string? MotherRatio, string? Cash,
    string? Hunter, string? Faster, string? Blader, string? Deimos, string? Yaksha,
    string? Dancer, string? Farter, string? Cirrus, string? Smoker)
{
    internal decimal? ArmoredDamage => decimal.TryParse(Blader, NumberStyles.AllowDecimalPoint,
        CultureInfo.InvariantCulture, out var damage) ? damage * 0.39m : null;

    private static readonly Regex Assignment = new(
        """^\s*(?<name>[a-zA-Z_]+)\s+(?:"(?<value>[a-zA-Z0-9.]+)"|(?<value>[a-zA-Z0-9.]+))\s*(?://.*)?$""");

    internal static MapParameters? Parse(string cfg)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var lines = new StringReader(cfg.TrimStart('\uFEFF'));
        while (lines.ReadLine() is { } line)
        {
            var match = Assignment.Match(line);
            if (match.Success) values[match.Groups["name"].Value] = match.Groups["value"].Value;
        }
        return FromValues(values);
    }

    private static MapParameters? FromValues(Dictionary<string, string> values)
    {
        bool hasNumber = false;
        // Validate the token without changing precision or trailing zeros in the displayed value.
        string? Number(string key)
        {
            var raw = values.GetValueOrDefault(key);
            if (!decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out var value) || value > 100000) return null;
            hasNumber = true;
            return raw;
        }

        bool? random = values.GetValueOrDefault("ze_infect_sort_by_immunity")?.ToLowerInvariant() switch
        {
            "false" or "0" => true,
            "true" or "1" => false,
            _ => null
        };
        var motherRatio = values.GetValueOrDefault("ze_infect_mother_ratio");
        if (!int.TryParse(motherRatio, NumberStyles.None, CultureInfo.InvariantCulture, out var ratio) ||
            ratio is < 1 or > 64) motherRatio = null;
        var result = new MapParameters(
            Number("ze_knockback_scale"), Number("sv_falldamage_scale"), random, motherRatio, Number("ze_cash_damage_zombie"),
            Number("ze_skill_hunter_power"), Number("ze_skill_faster_speed"), Number("ze_skill_blader_damage"),
            Number("ze_skill_deimos_amount"), Number("ze_skill_yaksha_damage"), Number("ze_skill_dancer_speed"),
            Number("ze_skill_farter_regen"), Number("ze_skill_cirrus_range"), Number("ze_skill_smoker_range"));
        return hasNumber || random.HasValue || motherRatio is not null ? result : null;
    }

    // fyscs/cs2 0aab7f1b, 2001/csgo/cfg/map-configs/{ze_*,_template}.cfg.
    private static readonly Lazy<Dictionary<string, MapParameters>> Snapshot = new(() =>
    {
        using var reader = new StreamReader(typeof(MapParameters).Assembly.GetManifestResourceStream("map-parameters.tsv")!);
        var keys = reader.ReadLine()!.Split('\t');
        var maps = new Dictionary<string, MapParameters>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var cells = line.Split('\t');
            if (FromValues(keys.Zip(cells).ToDictionary(pair => pair.First, pair => pair.Second)) is { } data)
                maps.Add(cells[0], data);
        }
        return maps;
    });

    internal static MapParameters? Bundled(string map) => Snapshot.Value.GetValueOrDefault(map);
    internal static MapParameters Template => Snapshot.Value["_template"];
}

internal sealed record MapParameterResult(MapParameters Data, string Status, bool IsTemplate = false);

internal sealed class MapParameterRepository : IDisposable
{
    private const string BaseUrl = "https://raw.githubusercontent.com/fyscs/cs2/master/2001/csgo/cfg/map-configs/";
    private readonly HttpClient http;
    private readonly Dictionary<string, (MapParameterResult Result, DateTimeOffset Until)> cache = new();

    internal MapParameterRepository(HttpClient? client = null) =>
        http = client ?? new HttpClient { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 128 * 1024 };

    internal static MapParameterResult Local(string map, string reason) =>
        map != "_template" && MapParameters.Bundled(map) is { } local
            ? new(local, reason + " · 内置配置")
            : new(MapParameters.Template, reason + " · 模板配置", true);

    internal Task<MapParameterResult> GetAsync(string map, CancellationToken token)
    {
        if (!Regex.IsMatch(map, @"\Aze_[a-z0-9_-]{1,120}\z"))
            throw new ArgumentException("地图参数仅适用于 ZE 地图。", nameof(map));
        return FetchAsync(map, token);
    }

    private async Task<MapParameterResult> FetchAsync(string map, CancellationToken token)
    {
        bool template = map == "_template";
        if (cache.TryGetValue(map, out var saved) && saved.Until > DateTimeOffset.UtcNow) return saved.Result;
        MapParameterResult result;
        int lifetime = 30;
        try
        {
            using var response = await http.GetAsync(BaseUrl + map + ".cfg", token);
            if (!template && response.StatusCode == HttpStatusCode.NotFound)
                result = await FetchAsync("_template", token);
            else
            {
                response.EnsureSuccessStatusCode();
                var data = MapParameters.Parse(await response.Content.ReadAsStringAsync(token));
                if (data is not null) lifetime = 600;
                result = data is null ? Local("_template", "配置无法解析") :
                    template ? new(data, "模板配置 · 在线", true) : new(data, "在线配置");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            token.ThrowIfCancellationRequested();
            result = Local(map, "联网失败");
        }
        token.ThrowIfCancellationRequested();
        cache[map] = (result, DateTimeOffset.UtcNow.AddSeconds(lifetime));
        return result;
    }

    public void Dispose() => http.Dispose();
}

internal sealed class MapParameterSession
{
    private (string Map, int? Server) scope;
    internal bool Visible { get; private set; }

    internal void Dismiss() => Visible = false;

    internal bool Update(Broadcast current, bool autoShow, bool toggle = false, PlayerHost host = PlayerHost.Parameters)
    {
        if (!current.IsZe && (current.Player is null || !PlayerStats.Supports(current.Map) || host != PlayerHost.Parameters))
        {
            scope = default;
            Visible = false;
            return false;
        }
        var next = (current.Map, current.ServerNumber);
        bool changed = scope != next;
        if (toggle) Visible = !Visible;
        else if (changed && autoShow) Visible = true;
        scope = next;
        return Visible && (toggle || changed);
    }
}
