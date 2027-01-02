using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;
using System.Windows.Interop;

namespace FysZeRewardOverlay;

public enum MapSource { Broadcast, Gsi }
public enum RewardValueAlignment { Right, Left, Center }
public readonly record struct ParameterPosition(int X, int Y);

public sealed class Settings
{
    internal const double DefaultScale = 0.8;
    internal const double MinScale = 0.4;
    internal const double MaxScale = 1.8;
    internal const double DefaultBackgroundOpacity = 0.35;
    internal const double DefaultLeft = 2234;
    internal const double DefaultTop = 250;
    internal const int MaxRowSpacing = 48;
    internal const int MinColumnSpacing = -48;
    internal const int MaxColumnSpacing = 128;
    internal const bool NativeDamageEnabled = false;
    internal const int MaxRewardRefreshMinutes = 4320;
    internal const int DefaultRoundRetentionDays = 14;
    internal const int DefaultAutoUpdateDays = 3;
    internal const int MaxAutoUpdateDays = 365;
    internal const OverlayField DefaultHiddenFields = OverlayField.Heading | OverlayField.MapTitle |
        OverlayField.MapName | OverlayField.Stage | OverlayField.Source | OverlayField.HotkeyHint;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MapSource MapSource { get; set; }
    public bool IsSvip { get; set; }
    private bool useNativeDamage;
    public bool UseNativeDamage
    {
        get => NativeDamageEnabled && useNativeDamage;
        set => useNativeDamage = value;
    }
    public string BroadcastPath { get; set; } = BroadcastFiles.DefaultPath;
    public string ToggleHotkey { get; set; } = "Ctrl+Shift+F8";
    public string MoveHotkey { get; set; } = "Ctrl+Shift+F9";
    public string SettingsHotkey { get; set; } = "Ctrl+Shift+F10";
    public string MapParametersHotkey { get; set; } = "Alt+O";
    public string MoveMapParametersHotkey { get; set; } = "Alt+N";
    public string CrosshairHotkey { get; set; } = "Ctrl+Alt+K";
    public CrosshairAppearance Crosshair { get; set; } = new();
    public ParameterPosition? MapParametersPosition { get; set; }
    public bool AutoShowMapParameters { get; set; }
    public bool AutoCloseMapParameters { get; set; }
    public int MapParametersCloseSeconds { get; set; } = 10;
    public ParameterAppearance MapParametersAppearance { get; set; } = new();
    public PlayerAppearance PlayerAppearance { get; set; } = new();
    public string StageUpHotkey { get; set; } = "Shift+=";
    public string StageDownHotkey { get; set; } = "Shift+-";
    public double BackgroundOpacity { get; set; } = DefaultBackgroundOpacity;
    public double Scale { get; set; } = DefaultScale;
    public int RowSpacing { get; set; }
    public int ColumnSpacing { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public RewardValueAlignment ValueAlignment { get; set; }
    public int PollIntervalMilliseconds { get; set; } = 600;
    public int RewardRefreshMinutes { get; set; } = 10;
    public int RoundRetentionDays { get; set; } = DefaultRoundRetentionDays;
    public int AutoUpdateDays { get; set; } = DefaultAutoUpdateDays;
    public bool ObsEnabled { get; set; }
    public bool KzEnabled { get; set; } = true;
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public KzMode KzMode { get; set; }
    public string OverlayFontFamily { get; set; } = FontCatalog.DefaultName;
    public OverlayTextStyle GlobalTextStyle { get; set; } = new();
    public Dictionary<OverlayField, OverlayTextStyle> FieldTextStyles { get; set; } = new();
    public Dictionary<string, string> KzTextColors { get; set; } = new();
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public OverlayField HiddenFields { get; set; } = DefaultHiddenFields;
    public OverlayField[] DisplayOrder { get; set; } = (OverlayField[])OverlayOptions.ReorderableFields.Clone();
    public double? Left { get; set; }
    public double? Top { get; set; }
    public bool Locked { get; set; } = true;

    // Property initializers preserve the defaults of older, partial settings files.
    public static Settings CreateDefault() => new()
    {
        ToggleHotkey = "Alt+P",
        MoveHotkey = "Alt+M",
        Scale = 0.85,
        RowSpacing = 6,
        ColumnSpacing = -24,
        ValueAlignment = RewardValueAlignment.Left,
        PollIntervalMilliseconds = 10000,
        RewardRefreshMinutes = 1440,
        GlobalTextStyle = new(Size: 28),
        HiddenFields = OverlayField.Heading | OverlayField.MapTitle | OverlayField.Stage |
            OverlayField.Source | OverlayField.HotkeyHint | OverlayField.ErrorDetail,
        Left = DefaultLeft,
        Top = DefaultTop
    };

    public static Settings Load(string directory)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "settings.json")));
            return document.RootElement.ValueKind == JsonValueKind.Null ? CreateDefault() : FromJson(document.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return CreateDefault();
        }
    }

    public static Settings Import(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        var writableProperties = JsonSerializerOptions.Default.GetTypeInfo(typeof(Settings)).Properties;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.EnumerateObject().Any(property => writableProperties.Any(candidate => candidate.Set is not null && candidate.Name == property.Name)))
            throw new JsonException("请选择 ZE 奖励悬浮窗的 JSON 配置文件。");

        var settings = FromJson(root);
        if (root.TryGetProperty(nameof(RoundRetentionDays), out var retention) && retention.GetInt32() < 0)
            throw new JsonException("回合明细保留天数不能为负数。");
        if (settings.BroadcastPath.Length > 0)
        {
            if (!BroadcastFiles.TryNormalize(settings.BroadcastPath, out var normalized))
                throw new JsonException("配置中的直播助手叠层文本路径无效，请填写绝对路径。");
            settings.BroadcastPath = normalized;
        }
        return settings;
    }

    private static Settings FromJson(JsonElement root)
    {
        var settings = root.Deserialize<Settings>()!.Validate();
        // Older profiles used Alt+O for dragging. Leave unrelated custom bindings intact.
        bool Same(string a, string b) => Shortcut.TryParse(a, out var x) && Shortcut.TryParse(b, out var y) && x == y;
        string FreeKey(params string[] preferred) => preferred.Concat(Enumerable.Range(1, 11).Select(i => $"Ctrl+Alt+F{i}"))
            .First(key => !settings.Hotkeys.Any(used => Same(used, key)));
        if (!root.TryGetProperty(nameof(MapParametersHotkey), out _))
        {
            if (Same(settings.MoveHotkey, "Alt+O")) settings.MoveHotkey = FreeKey("Alt+M", "Ctrl+Shift+F9");
            else if (settings.Hotkeys.Count(key => Same(key, "Alt+O")) > 1) settings.MapParametersHotkey = FreeKey("Alt+M", "Alt+Shift+O");
        }
        if (!root.TryGetProperty(nameof(MoveMapParametersHotkey), out _) && settings.Hotkeys.Count(key => Same(key, "Alt+N")) > 1)
            settings.MoveMapParametersHotkey = FreeKey("Alt+Shift+N", "Ctrl+Alt+N");
        if (!root.TryGetProperty(nameof(CrosshairHotkey), out _) && settings.Hotkeys.Count(key => Same(key, settings.CrosshairHotkey)) > 1)
            settings.CrosshairHotkey = FreeKey("Ctrl+Alt+Shift+K");
        return settings;
    }

    private Settings Validate()
    {
        MapParametersCloseSeconds = Math.Clamp(MapParametersCloseSeconds, 5, 60);
        MapParametersAppearance = (MapParametersAppearance ?? new()).Validated();
        PlayerAppearance = (PlayerAppearance ?? new()).Validated();
        Crosshair = (Crosshair ?? new()).Validated();
        BackgroundOpacity = double.IsFinite(BackgroundOpacity) ? Math.Clamp(BackgroundOpacity, 0, 0.95) : DefaultBackgroundOpacity;
        Scale = double.IsFinite(Scale) ? Math.Clamp(Scale, MinScale, MaxScale) : DefaultScale;
        RowSpacing = Math.Clamp(RowSpacing, 0, MaxRowSpacing);
        ColumnSpacing = Math.Clamp(ColumnSpacing, MinColumnSpacing, MaxColumnSpacing);
        if (!Enum.IsDefined(ValueAlignment)) ValueAlignment = RewardValueAlignment.Right;
        if (Left.HasValue && !double.IsFinite(Left.Value)) Left = null;
        if (Top.HasValue && !double.IsFinite(Top.Value)) Top = null;
        if (!Enum.IsDefined(MapSource)) MapSource = MapSource.Broadcast;
        if (!Enum.IsDefined(KzMode)) KzMode = KzMode.Auto;
        if (string.IsNullOrWhiteSpace(BroadcastPath)) BroadcastPath = MapSource == MapSource.Gsi ? "" : BroadcastFiles.DefaultPath;
        PollIntervalMilliseconds = Math.Clamp(PollIntervalMilliseconds, 200, 60000);
        RewardRefreshMinutes = Math.Clamp(RewardRefreshMinutes, 1, MaxRewardRefreshMinutes);
        if (RoundRetentionDays < 0) RoundRetentionDays = DefaultRoundRetentionDays;
        AutoUpdateDays = Math.Clamp(AutoUpdateDays, 0, MaxAutoUpdateDays);
        if (string.IsNullOrWhiteSpace(OverlayFontFamily)) OverlayFontFamily = FontCatalog.DefaultName;
        GlobalTextStyle = GlobalTextStyle?.Validated() ?? new();
        FieldTextStyles = (FieldTextStyles ?? new())
            .Where(entry => OverlayTypography.Labels.ContainsKey(entry.Key) && entry.Value is not null)
            .ToDictionary(entry => entry.Key, entry => entry.Value.Validated());
        KzTextColors = (KzTextColors ?? new())
            .Where(entry => Array.IndexOf(KzTypography.ColorTargets, entry.Key) >= 0 &&
                entry.Value is string color && OverlayTextStyle.IsValidColor(color))
            .ToDictionary(entry => entry.Key, entry => entry.Value.ToUpperInvariant());
        HiddenFields &= OverlayField.All;
        var defaultOrder = OverlayOptions.ReorderableFields;
        DisplayOrder = (DisplayOrder ?? Array.Empty<OverlayField>()).Intersect(defaultOrder).Union(defaultOrder).ToArray();
        return this;
    }

    public void Save(string directory)
    {
        Directory.CreateDirectory(directory);
        Export(Path.Combine(directory, "settings.json"));
    }

    public void Export(string path) =>
        AtomicFile.Write(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));

    public Settings Copy()
    {
        var copy = (Settings)MemberwiseClone();
        copy.MapParametersAppearance = MapParametersAppearance with { Styles = new(MapParametersAppearance.Styles) };
        copy.PlayerAppearance = PlayerAppearance with { Styles = new(PlayerAppearance.Styles), HiddenFields = new(PlayerAppearance.HiddenFields) };
        copy.FieldTextStyles = new(FieldTextStyles);
        copy.KzTextColors = new(KzTextColors);
        copy.DisplayOrder = (OverlayField[])DisplayOrder.Clone();
        return copy;
    }
    [JsonIgnore]
    public string[] Hotkeys => new[] { ToggleHotkey, MoveHotkey, SettingsHotkey, MapParametersHotkey, MoveMapParametersHotkey, CrosshairHotkey, StageUpHotkey, StageDownHotkey };
    internal int ActiveHotkeyCount => MapSource == MapSource.Gsi ? 8 : 6;
    public bool Hides(OverlayField field) => (HiddenFields & field) != 0;
    public OverlayTextStyle TextStyleFor(OverlayField field) => FieldTextStyles.TryGetValue(field, out var style)
        ? style.WithFallback(GlobalTextStyle) : GlobalTextStyle;
}

public readonly record struct Shortcut(uint Modifiers, uint VirtualKey)
{
    private static readonly Dictionary<Key, string> Names = new()
    {
        [Key.OemPlus] = "=", [Key.OemMinus] = "-", [Key.OemComma] = ",", [Key.OemPeriod] = ".",
        [Key.OemQuestion] = "/", [Key.OemSemicolon] = ";", [Key.OemQuotes] = "'", [Key.OemTilde] = "`",
        [Key.OemOpenBrackets] = "[", [Key.OemCloseBrackets] = "]", [Key.OemPipe] = "\\",
        [Key.Return] = "Enter", [Key.Back] = "Backspace", [Key.Escape] = "Esc",
        [Key.Capital] = "CapsLock", [Key.Prior] = "PageUp", [Key.Next] = "PageDown",
        [Key.Snapshot] = "PrintScreen", [Key.Scroll] = "ScrollLock",
        [Key.Add] = "NumPadAdd", [Key.Subtract] = "NumPadSubtract", [Key.Multiply] = "NumPadMultiply",
        [Key.Divide] = "NumPadDivide", [Key.Decimal] = "NumPadDecimal"
    };
    private static readonly Dictionary<string, Key> KeysByName = Names.ToDictionary(p => p.Value, p => p.Key, StringComparer.OrdinalIgnoreCase);

    internal static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
        or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    public static bool TryParse(string text, out Shortcut result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        uint modifiers = 0;
        Key key = Key.None;
        foreach (var word in text.Split('+', StringSplitOptions.TrimEntries))
        {
            switch (word.ToUpperInvariant())
            {
                case "CTRL": case "CONTROL": modifiers |= 2; break;
                case "ALT": modifiers |= 1; break;
                case "SHIFT": modifiers |= 4; break;
                case "WIN": case "WINDOWS": modifiers |= 8; break;
                default:
                    if (key != Key.None || word.Length == 0) return false;
                    if (KeysByName.TryGetValue(word, out key)) break;
                    string name = word.Length == 1 && char.IsAsciiDigit(word[0]) ? "D" + word : word;
                    if (!name.All(char.IsAsciiLetterOrDigit) || !char.IsAsciiLetter(name[0]) ||
                        !Enum.TryParse(name, true, out key) || key == Key.None) return false;
                    break;
            }
        }
        if (IsModifier(key) || key is Key.None or Key.F12 or Key.System or Key.ImeProcessed or Key.DeadCharProcessed) return false;
        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return false;
        result = new(modifiers, vk);
        return true;
    }
    internal static string? Format(Key key, ModifierKeys mods)
    {
        string name = key is >= Key.D0 and <= Key.D9 ? key.ToString()[1..] : Names.GetValueOrDefault(key, key.ToString());
        string value = ((mods & ModifierKeys.Control) != 0 ? "Ctrl+" : "") + ((mods & ModifierKeys.Alt) != 0 ? "Alt+" : "")
            + ((mods & ModifierKeys.Shift) != 0 ? "Shift+" : "") + ((mods & ModifierKeys.Windows) != 0 ? "Win+" : "") + name;
        return TryParse(value, out _) ? value : null;
    }

    internal static Key EventKey(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey, _ => e.Key
    };
    public static string? FromEvent(KeyEventArgs e) => Format(EventKey(e), Keyboard.Modifiers);
}

public sealed class HotkeyManager : IDisposable
{
    private readonly IntPtr handle;
    private readonly HwndSource source;
    private readonly Action<int> action;
    private Shortcut[] registered = Array.Empty<Shortcut>();
    public int RegisteredCount => registered.Length;
    public HotkeyManager(IntPtr handle, Action<int> action)
    {
        this.handle = handle;
        this.action = action;
        source = HwndSource.FromHwnd(handle);
        source.AddHook(Hook);
    }
    public bool Apply(string[] values, out string error) => Apply(values, values.Length, out error);

    internal bool Apply(string[] values, int activeCount, out string error)
    {
        var next = new List<Shortcut>();
        foreach (var value in values)
        {
            if (!Shortcut.TryParse(value, out var shortcut)) { error = "快捷键无效：" + value + "。请按单键或组合键，F12 为系统保留键。"; return false; }
            if (next.Contains(shortcut)) { error = "快捷键不能重复。"; return false; }
            next.Add(shortcut);
        }
        next.RemoveRange(activeCount, next.Count - activeCount);
        var previous = registered;
        Unregister();
        for (int i = 0; i < next.Count; i++)
        {
            if (!Native.RegisterHotKey(handle, i + 1, next[i].Modifiers | 0x4000, next[i].VirtualKey))
            {
                for (int j = 0; j < i; j++) Native.UnregisterHotKey(handle, j + 1);
                var restored = new List<Shortcut>();
                for (int j = 0; j < previous.Length; j++)
                    if (Native.RegisterHotKey(handle, j + 1, previous[j].Modifiers | 0x4000, previous[j].VirtualKey)) restored.Add(previous[j]);
                registered = previous;
                error = "快捷键 " + values[i] + " 被系统保留或已被其他程序占用，请换一个键。" + (restored.Count != previous.Length ? " 原快捷键未全部恢复，可从托盘打开设置。" : "");
                return false;
            }
        }
        registered = next.ToArray();
        error = "";
        return true;
    }
    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0312) { handled = true; action(wParam.ToInt32()); }
        return IntPtr.Zero;
    }
    private void Unregister() { for (int i = 0; i < registered.Length; i++) Native.UnregisterHotKey(handle, i + 1); registered = Array.Empty<Shortcut>(); }
    public void Dispose() { Unregister(); source.RemoveHook(Hook); }
}

internal static class Native
{
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] internal static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] internal static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
    internal static void MoveWindow(IntPtr window, int x, int y) =>
        SetWindowPos(window, IntPtr.Zero, x, y, 0, 0, 0x1 | 0x4 | 0x10); // Keep size, z-order and activation.
    internal static void SetClickThrough(IntPtr window, bool enabled)
    {
        const int transparent = 0x20, noActivate = 0x08000000, toolWindow = 0x80;
        var styles = GetWindowLong(window, -20) | toolWindow;
        styles = enabled ? styles | transparent | noActivate : styles & ~transparent & ~noActivate;
        SetWindowLong(window, -20, styles);
        SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x20);
    }
}
