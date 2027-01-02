using System;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace FysZeRewardOverlay;

public sealed class OverlayWindow : Window
{
    private Settings settings;
    private readonly string directory;
    private readonly bool demo;
    private readonly bool interactiveSetup;
    private readonly RewardRepository rewards;
    private readonly GameStatistics statistics;
    private readonly KzMaps kzMaps = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly DispatcherTimer gsiStatusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private HotkeyManager? hotkeys;
    private Forms.NotifyIcon? tray;
    private TrayMenu? trayMenu;
    private System.Drawing.Icon? trayIcon;
    private SettingsWindow? settingsWindow;
    private readonly MapParameterSession parameterSession = new();
    private readonly DispatcherTimer parameterCloseTimer = new();
    private MapParameterWindow? parameterWindow;
    private readonly PlayerCard playerCard = new();
    private readonly Viewbox playerView = new() { StretchDirection = StretchDirection.DownOnly };
    private bool playerMode;
    private CrosshairWindow? crosshairWindow;
    internal AppUpdates? Updates { get; init; }
    internal int AutoUpdateDays => settings.AutoUpdateDays;
    internal Window UpdateDialogOwner => settingsWindow is { IsVisible: true, WindowState: not WindowState.Minimized } window ? window : this;
    internal void NotifyGsi(GsiSetup setup) => tray?.ShowBalloonTip(5000, "CS2 GSI", setup.Description,
        setup.Status == GsiStatus.Updated ? Forms.ToolTipIcon.Info : Forms.ToolTipIcon.Warning);
    private GsiListener? gsi;
    private string gsiError = "";
    private KzModeLog? kzModeLog;
    private long nextKzLogSearch;
    private string detectedKzMap = "";
    private ObsBrowserSource? obs;
    private RewardCard? obsCard;
    private string obsError = "";
    private (string Map, int? Server)? stageOffsetScope;
    private int stageOffset;
    private readonly RewardCard card;
    private bool loading;
    private bool quitting;
    private string identity = "";
    private int generation;
    private DisplayInfo? lastDisplay;
    private bool inputUnavailable;
    private string notifiedMissingPath = "";
    private (Point Cursor, Point Window)? dragStart;

    public OverlayWindow(Settings settings, string directory, bool demo, bool interactiveSetup = true)
    {
        this.settings = settings;
        this.directory = directory;
        this.demo = demo;
        this.interactiveSetup = interactiveSetup;
        rewards = new RewardRepository(Path.Combine(directory, "cache"));
        statistics = new GameStatistics(directory, roundRetentionDays: settings.RoundRetentionDays);
        ApplyUpdateIntervals();
        Title = demo ? "ZE 奖励悬浮窗 · 演示" : "ZE 奖励悬浮窗";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        UseLayoutRounding = true;
        card = new RewardCard(OpenSettings, ToggleLock, SelectBroadcastFile);
        Content = card.Element;
        playerView.Child = playerCard;
        SourceInitialized += (_, _) =>
        {
            hotkeys = new HotkeyManager(new WindowInteropHelper(this).Handle, HandleHotkey);
            CreateTray();
            if (!hotkeys.Apply(settings.Hotkeys, settings.ActiveHotkeyCount, out var error))
            {
                for (int count = Math.Min(6, settings.ActiveHotkeyCount - 1); count >= 3; count--)
                    if (hotkeys.Apply(settings.Hotkeys[..count], out _)) break;
                Dispatcher.BeginInvoke(() => { OpenSettings(); settingsWindow?.SetError(error); });
            }
            ApplyAppearance();
        };
        Loaded += (_, _) =>
        {
            ApplyMapSource();
            ApplyObsSettings();
            Tick();
            UpdateKzMap();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, PlaceWindow);
            timer.Start();
            gsiStatusTimer.Start();
            if (!demo && interactiveSetup && inputUnavailable) OpenSettings();
        };
        timer.Tick += (_, _) => Tick();
        parameterCloseTimer.Tick += (_, _) => DismissParameters();
        gsiStatusTimer.Tick += (_, _) =>
        {
            UpdateGsiStatus();
            UpdateKzMap();
            var live = gsi?.OverlayMap;
            statistics.CheckDate();
            settingsWindow?.UpdateStatistics(statistics);
            if (!demo && lastDisplay is { Reward: not null } displayed) RenderWithEstimate(displayed);
            if (playerMode != (live?.Player is not null)) Tick();
            else if (playerMode) return;
            else if (live is not null) UpdateParameters(live);
            else if (!demo && gsi?.State == GsiListener.ConnectionState.TimedOut && parameterSession.Visible)
                UpdateParameters(ParameterFallback());
        };
        Closing += (_, e) => { if (!quitting) { e.Cancel = true; Hide(); } };
        Closed += (_, _) =>
        {
            timer.Stop();
            gsiStatusTimer.Stop();
            parameterCloseTimer.Stop();
            parameterWindow?.Close();
            crosshairWindow?.Close();
            hotkeys?.Dispose();
            tray?.Dispose();
            trayMenu?.Dispose();
            trayIcon?.Dispose();
            gsi?.Dispose();
            obs?.Dispose();
            rewards.Dispose();
        };
        MouseLeftButtonDown += StartDrag;
        MouseMove += MoveDrag;
        MouseLeftButtonUp += (_, _) => { if (dragStart is not null) ReleaseMouseCapture(); };
        LostMouseCapture += OnLostDragCapture;
        MouseRightButtonUp += (_, _) =>
        {
            if (this.settings.Locked) return;
            if (playerMode) ToggleLock(); else card.OpenMoveMenu();
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !this.settings.Locked) ToggleLock(); };
    }

    private void StartDrag(object sender, MouseButtonEventArgs e)
    {
        if (settings.Locked || e.Handled || !CaptureMouse()) return;
        dragStart = (PointToScreen(e.GetPosition(this)), PointToScreen(new Point()));
        e.Handled = true;
    }

    private void MoveDrag(object sender, MouseEventArgs e)
    {
        if (dragStart is null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { ReleaseMouseCapture(); return; }
        MoveDragTo(PointToScreen(e.GetPosition(this)));
    }

    private void MoveDragTo(Point cursor)
    {
        if (dragStart is not { } start) return;
        var position = start.Window + (cursor - start.Cursor);
        Native.MoveWindow(new WindowInteropHelper(this).Handle, (int)Math.Round(position.X), (int)Math.Round(position.Y));
    }

    private void OnLostDragCapture(object sender, MouseEventArgs e)
    {
        if (e.OriginalSource == this) CompleteDrag();
    }

    private void CompleteDrag()
    {
        if (dragStart is not { } start) return;
        dragStart = null;
        if (PointToScreen(new Point()) == start.Window) return;
        settings.Left = Left;
        settings.Top = Top;
        SaveSettings();
    }

    internal static TextBlock Text(string value, double size, string color, bool bold = false) => new()
    {
        Text = value, FontSize = size, Foreground = Brush(color), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };
    internal static SolidColorBrush Brush(string color) => (SolidColorBrush)new BrushConverter().ConvertFromString(color)!;
    private void Tick()
    {
        if (quitting) return;
        if (demo)
        {
            if (parameterSession.Visible) UpdateParameters(new(RewardCard.Sample.Map, "", null, "", ""));
            Render(RewardCard.Sample);
            return;
        }
        var live = gsi?.OverlayMap;
        if (live?.Player is { } player)
        {
            UpdateParameters(live);
            if (!playerMode)
            {
                playerMode = true;
                generation++;
                inputUnavailable = false;
                identity = "";
                lastDisplay = null;
                stageOffsetScope = null;
                stageOffset = 0;
                settingsWindow?.UpdateInferredStage(live, null, 0);
                ClearObsFrame();
            }
            ShowPlayerCard(player);
            return;
        }
        if (playerMode)
        {
            playerMode = false;
            Content = card.Element;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, PlaceWindow);
        }
        if (IsCurrentKzMap())
        {
            UpdateParameters(gsi!.Read(""));
            return;
        }
        var broadcast = ReadMap();
        UpdateParameters(live ?? ParameterFallback(broadcast));
        var data = rewards.GetLastResult(broadcast.Map);
        bool mapChanged = identity != broadcast.Identity;
        if (mapChanged && data is null && broadcast.CanFetchRewards)
            data = rewards.GetLocalFallback(broadcast.Map);
        settingsWindow?.UpdateInferredStage(broadcast, data, stageOffset);
        inputUnavailable = broadcast.FileUnavailable;
        if (inputUnavailable && interactiveSetup && notifiedMissingPath != settings.BroadcastPath)
        {
            notifiedMissingPath = settings.BroadcastPath;
            tray?.ShowBalloonTip(5000, BroadcastFiles.SelectLabel, "当前无法读取" + BroadcastFiles.DisplayName +
                "。右键托盘选择文本，或按 " + settings.SettingsHotkey + " 打开设置。", Forms.ToolTipIcon.Info);
        }
        else if (!inputUnavailable) notifiedMissingPath = "";
        if (mapChanged)
        {
            identity = broadcast.Identity;
            generation++;
            RenderWithEstimate(DisplayInfo.Resolve(broadcast, data), updateReward: true);
        }
        else if (lastDisplay is { Available: true } displayed &&
            (settings.UseNativeDamage ? displayed.RoundDamage != broadcast.RoundDamage : displayed.Kills != broadcast.Kills))
        {
            RenderWithEstimate(displayed with { Kills = broadcast.Kills, RoundDamage = broadcast.RoundDamage });
        }
        if (!broadcast.CanFetchRewards || loading) return;
        FetchAndRender(broadcast, generation);
    }

    private async void FetchAndRender(Broadcast broadcast, int version)
    {
        loading = true;
        bool retry = false;
        try
        {
            var data = await rewards.GetAsync(broadcast.Map);
            // Re-read after every await: never put the previous map's result on a new map.
            if (!quitting && !IsCurrentKzMap() && !playerMode && gsi?.OverlayMap?.Player is null)
            {
                var latest = ReadMap();
                if (version == generation && latest.Identity == broadcast.Identity)
                {
                    settingsWindow?.UpdateInferredStage(latest, data, stageOffset);
                    RenderWithEstimate(DisplayInfo.Resolve(latest, data), updateReward: true);
                }
                else retry = true;
            }
        }
        finally { loading = false; }
        if (retry) Tick();
    }

    private void ApplyMapSource()
    {
        if (!demo && gsi is null)
        {
            if (GsiListener.Start(out gsiError) is { } listener) AttachGsi(listener);
        }
        if (settings.MapSource == MapSource.Broadcast)
        {
            stageOffsetScope = null;
            stageOffset = 0;
        }
        UpdateGsiStatus();
    }

    internal void AttachGsi(GsiListener listener)
    {
        gsi = listener;
        listener.FrameReceived += frame => Dispatcher.BeginInvoke(() =>
        {
            if (quitting) return;
            var finished = statistics.Observe(frame, settings);
            if (finished is not null && !settings.Hides(OverlayField.MapPoints))
                tray?.ShowBalloonTip(5000, "ZE 换图结算 · " + finished.Map,
                    $"预计 {finished.Points} 云点（通关 {finished.Passes}，低保 {finished.Minimum}）", Forms.ToolTipIcon.Info);
            if (statistics.RoundStarted)
            {
                Tick();
                var game = GsiListener.ResolveBroadcast(frame.Map, frame.Server, frame.CtScore, settings.BroadcastPath);
                if (settings.MapSource == MapSource.Gsi) game = WithStageOffset(game);
                var data = rewards.GetLastResult(game.Map) ?? rewards.GetLocalFallback(game.Map);
                statistics.UseReward(DisplayInfo.Resolve(game, data));
            }
        });
        listener.CombatStatsChanged += OnCombatStatsChanged;
        listener.PlayerChanged += () => Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (playerMode) Tick();
        });
        listener.MapChanged += () => Dispatcher.BeginInvoke(() =>
        {
            if (quitting) return;
            Tick();
            UpdateKzMap();
        });
    }

    private void UpdateGsiStatus() => settingsWindow?.UpdateGsiStatus(gsi?.State, gsi?.CurrentRoundDamage, gsiError, demo);

    private bool IsCurrentKzMap() => settings.KzEnabled && gsi?.CurrentMap is { Length: > 0 } map &&
        (KzMaps.IsKzMap(map) || map == detectedKzMap);

    private void UpdateKzMap()
    {
        string map = gsi?.CurrentMap ?? "";
        if (!settings.KzEnabled || map.Length == 0)
        {
            kzModeLog = null;
            nextKzLogSearch = 0;
            string status = !settings.KzEnabled ? "KZ 地图探测已关闭" :
                gsiError.Length > 0 ? gsiError : gsi?.State == GsiListener.ConnectionState.TimedOut ? "CS2 GSI 推送已超时" : "等待 CS2 GSI 推送地图";
            settingsWindow?.UpdateKzMap("", status);
            ClearKzDisplay();
            return;
        }

        if (kzModeLog is null && Environment.TickCount64 >= nextKzLogSearch)
        {
            nextKzLogSearch = Environment.TickCount64 + 10000;
            if (SteamCs2.FindConfigDirectory() is { } cfg)
                kzModeLog = new KzModeLog(Path.Combine(cfg, "..", "console.log"));
        }
        var currentMode = kzModeLog?.Read(map) ?? KzMode.Auto;
        if (map.StartsWith("ze_", StringComparison.Ordinal) || PlayerStats.Supports(map) ||
            (currentMode == KzMode.Auto && !KzMaps.IsKzMap(map)))
        {
            settingsWindow?.UpdateKzMap(map, "当前为其他类型地图");
            ClearKzDisplay();
            return;
        }

        detectedKzMap = map;
        var result = kzMaps.Lookup(map);
        var tierMode = settings.KzMode == KzMode.Auto ? currentMode : settings.KzMode;
        var translated = settings.BroadcastPath.Length > 0 ? BroadcastReader.Read(settings.BroadcastPath) : null;
        string title = translated?.Map == map ? translated.Title : "";
        if (lastDisplay?.Kz is null)
        {
            identity = "";
            generation++;
        }
        inputUnavailable = false;
        Render(new DisplayInfo(true, map, title, null, null, "", "") { Kz = KzOverlayInfo.Resolve(result, currentMode, tierMode) });

        if (settingsWindow is null) return;
        string message = result switch
        {
            null => "正在查询 CS2KZ 官方 API…",
            { Failed: true } => "CS2KZ API 暂时无法查询，30 秒后自动重试",
            { Map: null } => "难度 · 非全球图",
            { Map.Courses.Count: 0 } => "CS2KZ 官方暂无路线难度",
            _ when tierMode == KzMode.Auto => "Tier · 同时显示 CKZ 和 VNL",
            _ when settings.KzMode != KzMode.Auto => $"Tier · 手动显示 {tierMode.ToString().ToUpperInvariant()}",
            _ => ""
        };
        if (result?.Map is { State: "invalid" })
            message = message.Length == 0 ? "官方地图版本已失效" : message + " · 官方地图版本已失效";
        settingsWindow.UpdateKzMap(map, message, currentMode, tierMode, result?.Map);
    }

    private void ClearKzDisplay()
    {
        detectedKzMap = "";
        if (lastDisplay?.Kz is not null) Tick();
    }

    private void OnCombatStatsChanged(bool killsChanged, bool damageChanged) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!playerMode && (settings.UseNativeDamage ? damageChanged : killsChanged)) Tick();
        });

    private Broadcast ReadMap()
    {
        if (settings.MapSource != MapSource.Gsi)
        {
            var text = BroadcastReader.Read(settings.BroadcastPath);
            return gsi?.AddCombatStats(text) ?? text;
        }
        var broadcast = gsi?.Read(settings.BroadcastPath) ?? BroadcastReader.Invalid(gsiError);
        var scope = (broadcast.Map, broadcast.ServerNumber);
        if (stageOffsetScope != scope)
        {
            stageOffsetScope = scope;
            stageOffset = 0;
        }
        return WithStageOffset(broadcast);
    }

    private Broadcast WithStageOffset(Broadcast broadcast) =>
        broadcast.CtScore is int score && stageOffsetScope == (broadcast.Map, broadcast.ServerNumber)
            ? broadcast with { Stage = (int)Math.Clamp((long)score + 1 + stageOffset, 1, int.MaxValue) }
            : broadcast;

    private void AdjustStageOffset(int step)
    {
        if (demo || settings.MapSource != MapSource.Gsi) return;
        var current = ReadMap();
        if (current.CtScore is not int score || current.Stage is not int stage) return;
        var data = rewards.GetLastResult(current.Map);
        if (data is null || current.GetSingleRewardStage(data).HasValue) return;
        int adjusted = (int)Math.Clamp((long)stage + step, 1, int.MaxValue);
        if (adjusted == stage) return;
        stageOffset = adjusted - (score + 1);
        Tick();
    }

    private void RenderWithEstimate(DisplayInfo info, bool updateReward = false)
    {
        if (updateReward) statistics.UseReward(info);
        var estimate = gsi?.State == GsiListener.ConnectionState.Receiving ? statistics.ForDisplay(info) : null;
        Render(info with { Estimate = estimate });
    }

    private void Render(DisplayInfo info)
    {
        info = settings.UseNativeDamage ? info with { Kills = null } : info with { RoundDamage = null };
        if (lastDisplay == info) return;
        lastDisplay = info;
        card.Render(info, inputUnavailable, demo);
        PublishObsFrame(info);
    }

    private void ApplyObsSettings()
    {
        obsError = "";
        if (settings.ObsEnabled)
        {
            try { obs ??= new ObsBrowserSource(); }
            catch (HttpListenerException ex) { obsError = ex.Message; }
            if (obs is not null)
            {
                obsCard ??= new RewardCard(() => { }, () => { }, () => { });
                var appearance = settings.Copy();
                // The broadcast card always uses its normal display appearance.
                appearance.Locked = true;
                obsCard.ApplyAppearance(appearance);
            }
        }
        else
        {
            obs?.Dispose();
            obs = null;
            obsCard = null;
        }
        UpdateObsStatus();
    }

    private void UpdateObsStatus() => settingsWindow?.UpdateObsStatus(obs is not null, obsError);

    private void PublishObsFrame(DisplayInfo info)
    {
        if (obs is null || obsCard is null) return;
        obsCard.Render(info, inputUnavailable, demo);
        using var png = new MemoryStream();
        RenderVisual(obsCard.Element, png, new Size(double.PositiveInfinity, double.PositiveInfinity));
        obs.Publish(png.ToArray());
    }

    private void ClearObsFrame()
    {
        if (obs is null) return;
        using var png = new MemoryStream();
        RenderVisual(new Border { Width = 1, Height = 1 }, png, new Size(1, 1));
        obs.Publish(png.ToArray());
    }

    private void ShowPlayerCard(PlayerSnapshot snapshot)
    {
        if (settings.PlayerAppearance.Host == PlayerHost.Parameters)
        {
            if (Content is not null) Content = null;
            return;
        }
        playerCard.Render(snapshot, settings.PlayerAppearance, !settings.Locked);
        playerView.MaxHeight = SystemParameters.WorkArea.Height;
        playerView.MaxWidth = SystemParameters.WorkArea.Width;
        if (Content == playerView) return;
        Content = playerView;
        UpdateLayout();
        PlaceWindow();
    }

    private void ApplyUpdateIntervals()
    {
        timer.Interval = TimeSpan.FromMilliseconds(settings.PollIntervalMilliseconds);
        rewards.RefreshInterval = TimeSpan.FromMinutes(settings.RewardRefreshMinutes);
    }

    public void SelectBroadcastFile()
    {
        var selected = BroadcastFiles.Select(this, settings.BroadcastPath);
        if (selected is null) return;
        var next = settings.Copy(); next.BroadcastPath = selected;
        var error = ApplySettings(next);
        if (error is not null) MessageBox.Show(error, "无法切换" + BroadcastFiles.DisplayName);
    }

    private void CreateTray()
    {
        using var iconResource = Application.GetResourceStream(Program.AppIconUri).Stream;
        trayIcon = new System.Drawing.Icon(iconResource, Forms.SystemInformation.SmallIconSize);
        tray = new Forms.NotifyIcon { Icon = trayIcon, Visible = true, Text = "ZE 奖励悬浮窗" };
        trayMenu = new TrayMenu();
        var visibility = trayMenu.AddAction("隐藏悬浮窗", ToggleVisibility);
        var lockState = trayMenu.AddAction("拖动悬浮窗", ToggleLock);
        trayMenu.AddAction("恢复悬浮窗位置", ResetPosition);
        trayMenu.AddDivider();
        var parameters = trayMenu.AddAction("显示地图参数", ToggleParameters);
        var parameterMove = trayMenu.AddAction("拖动地图参数窗", ToggleParameterMove);
        trayMenu.AddAction("恢复地图参数窗位置", ResetParameterPosition);
        var crosshair = trayMenu.AddAction("显示屏幕准心", ToggleCrosshair);
        trayMenu.AddDivider();
        trayMenu.AddAction("设置…", OpenSettings);
        trayMenu.AddAction(BroadcastFiles.SelectLabel, SelectBroadcastFile);
        trayMenu.AddAction("立即更新奖励", RefreshRewards);
        trayMenu.AddDivider();
        trayMenu.AddAction("退出", Quit);
        trayMenu.Opening += (_, _) =>
        {
            visibility.Text = IsVisible ? "隐藏悬浮窗" : "显示悬浮窗";
            bool playerPanel = playerMode && settings.PlayerAppearance.Host == PlayerHost.Parameters;
            string title = playerPanel ? "玩家数据" : "地图参数";
            parameters.Text = (parameterSession.Visible ? "关闭" : "显示") + title;
            parameters.Enabled = parameterMove.Enabled = !playerMode || playerPanel;
            crosshair.Text = crosshairWindow is null ? "显示屏幕准心" : "隐藏屏幕准心";
            parameterMove.Text = (parameterWindow?.MoveEnabled == true ? "锁定" : "拖动") + title + "窗";
            lockState.Text = settings.Locked ? "拖动悬浮窗" : "锁定悬浮窗";
        };
        tray.ContextMenuStrip = trayMenu;
        tray.DoubleClick += (_, _) => Dispatcher.Invoke(OpenSettings);
    }

    private void HandleHotkey(int id)
    {
        if (id < 1 || id > settings.ActiveHotkeyCount || settingsWindow?.CaptureRegisteredShortcut(settings.Hotkeys[id - 1]) == true) return;
        if (id == 1) ToggleVisibility();
        else if (id == 2) ToggleLock();
        else if (id == 3) OpenSettings();
        else if (id == 4) ToggleParameters();
        else if (id == 5) ToggleParameterMove();
        else if (id == 6) ToggleCrosshair();
        else if (id == 7) AdjustStageOffset(1);
        else if (id == 8) AdjustStageOffset(-1);
    }

    private void ToggleCrosshair()
    {
        if (crosshairWindow is not null)
        {
            crosshairWindow.Close();
            return;
        }
        crosshairWindow = new CrosshairWindow(settingsWindow?.CrosshairDraft ?? settings.Crosshair);
        crosshairWindow.Closed += (_, _) => crosshairWindow = null;
        crosshairWindow.Show();
    }

    private Broadcast ParameterFallback(Broadcast? current = null)
    {
        if (demo) return new Broadcast(RewardCard.Sample.Map, "", null, "", "");
        if (settings.MapSource == MapSource.Broadcast && current is not null) return current;
        return settings.BroadcastPath.Length > 0 ? BroadcastReader.Read(settings.BroadcastPath) :
            BroadcastReader.Invalid("等待 GSI 推送地图");
    }

    private void ToggleParameters()
    {
        var game = gsi?.OverlayMap ?? ParameterFallback();
        UpdateParameters(game, toggle: true);
    }

    private string ParameterMoveShortcut => hotkeys?.RegisteredCount >= 5 ? settings.MoveMapParametersHotkey : "";

    private void ToggleParameterMove()
    {
        if (!parameterSession.Visible) ToggleParameters();
        if (!parameterSession.Visible || parameterWindow is null) return;
        parameterWindow.SetMoveMode(parameterWindow.MoveEnabled ? null : ParameterMoveShortcut);
        ResetParameterTimer();
    }

    private void ResetParameterPosition()
    {
        settings.MapParametersPosition = null;
        parameterWindow?.SetPosition(null);
        if (!parameterSession.Visible) ToggleParameters();
        SaveSettings();
    }

    private void UpdateParameters(Broadcast game, bool toggle = false)
    {
        // WPF can raise Loaded before SourceInitialized. Only consume the first map after registration.
        if (hotkeys is null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (!quitting && hotkeys is not null) Tick(); });
            return;
        }
        bool wasVisible = parameterSession.Visible;
        bool restartTimer = parameterSession.Update(game, settings.AutoShowMapParameters && hotkeys.RegisteredCount >= 4,
            toggle, settings.PlayerAppearance.Host);
        if (parameterSession.Visible)
        {
            if (parameterWindow is null)
            {
                parameterWindow = new MapParameterWindow();
                parameterWindow.PositionSaved += position => { settings.MapParametersPosition = position; SaveSettings(); };
                parameterWindow.LockRequested += ToggleParameterMove;
                parameterWindow.Closing += (_, e) =>
                {
                    if (!quitting) { e.Cancel = true; DismissParameters(); }
                };
            }
            parameterWindow.SetPosition(settings.MapParametersPosition);
            if (parameterWindow.MoveEnabled) parameterWindow.SetMoveMode(ParameterMoveShortcut);
            if (game.Player is { } player) parameterWindow.DisplayPlayer(game.Map, player, settings.PlayerAppearance);
            else parameterWindow.Display(game, hotkeys.RegisteredCount >= 4 ? settings.MapParametersHotkey : "", demo, settings.MapParametersAppearance);
            if (restartTimer) ResetParameterTimer();
        }
        else if (wasVisible) DismissParameters();
    }

    private void ResetParameterTimer()
    {
        parameterCloseTimer.Stop();
        if (!parameterSession.Visible || parameterWindow?.MoveEnabled == true || !settings.AutoCloseMapParameters) return;
        parameterCloseTimer.Interval = TimeSpan.FromSeconds(settings.MapParametersCloseSeconds);
        parameterCloseTimer.Start();
    }

    private void DismissParameters()
    {
        parameterCloseTimer.Stop();
        parameterSession.Dismiss();
        parameterWindow?.Dismiss();
    }
    public void ToggleVisibility() { if (IsVisible) Hide(); else Show(); }
    public void ToggleLock()
    {
        if (dragStart is not null) ReleaseMouseCapture();
        settings.Locked = !settings.Locked;
        Show();
        ApplyAppearance();
        SaveSettings();
    }
    private void ApplyAppearance()
    {
        card.ApplyAppearance(settings);
        if (playerMode && gsi?.OverlayMap?.Player is { } player) ShowPlayerCard(player);
        Cursor = settings.Locked ? null : Cursors.SizeAll;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero) Native.SetClickThrough(handle, settings.Locked);
    }

    private void PlaceWindow()
    {
        var workArea = SystemParameters.WorkArea;
        double defaultLeft = Settings.DefaultLeft + ActualWidth <= workArea.Right
            ? Settings.DefaultLeft : workArea.Right - ActualWidth - 24;
        Left = Math.Clamp(settings.Left ?? defaultLeft, SystemParameters.VirtualScreenLeft, Math.Max(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - ActualWidth));
        Top = Math.Clamp(settings.Top ?? Settings.DefaultTop, SystemParameters.VirtualScreenTop, Math.Max(SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - ActualHeight));
    }
    public void ResetPosition()
    {
        settings.Left = null; settings.Top = null;
        Show(); UpdateLayout(); PlaceWindow(); SaveSettings();
    }
    public void OpenSettings()
    {
        if (settingsWindow is not null)
        {
            if (settingsWindow.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(settingsWindow);
            settingsWindow.Activate();
            return;
        }
        settingsWindow = new SettingsWindow(() => settings, ApplySettings, RefreshRewards, ResetPosition, ToggleLock, AdjustStageOffset)
        { Updates = Updates };
        settingsWindow.UpdateStatistics(statistics);
        settingsWindow.CrosshairPreviewChanged += style => crosshairWindow?.Update(style);
        settingsWindow.Closed += (_, _) =>
        {
            settingsWindow = null;
            crosshairWindow?.Update(settings.Crosshair);
        };
        UpdateGsiStatus();
        UpdateKzMap();
        UpdateObsStatus();
        settingsWindow.Show();
        settingsWindow.Activate();
        if (!demo && settings.MapSource == MapSource.Gsi)
        {
            var broadcast = ReadMap();
            settingsWindow.UpdateInferredStage(broadcast, rewards.GetLastResult(broadcast.Map), stageOffset);
        }
    }
    private string? ApplySettings(Settings next, bool keepPositionAndLock = true)
    {
        if (hotkeys is null) return "快捷键尚未初始化";
        if (!hotkeys.Apply(next.Hotkeys, next.ActiveHotkeyCount, out var error)) return error;
        if (keepPositionAndLock)
        {
            next.Left = settings.Left;
            next.Top = settings.Top;
            next.Locked = settings.Locked;
            next.MapParametersPosition = settings.MapParametersPosition;
        }
        try { next.Save(directory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            hotkeys.Apply(settings.Hotkeys, settings.ActiveHotkeyCount, out _);
            return "设置保存失败：" + ex.Message;
        }
        if (dragStart is not null)
        {
            dragStart = null;
            ReleaseMouseCapture();
        }
        if (settings.MapSource != next.MapSource) lastDisplay = null;
        bool timeoutChanged = settings.AutoCloseMapParameters != next.AutoCloseMapParameters ||
            settings.MapParametersCloseSeconds != next.MapParametersCloseSeconds;
        settings = next;
        statistics.SetRoundRetention(settings.RoundRetentionDays);
        settingsWindow?.UpdateStatistics(statistics);
        crosshairWindow?.Update(settings.Crosshair);
        parameterWindow?.SetPosition(settings.MapParametersPosition);
        if (timeoutChanged) ResetParameterTimer();
        identity = ""; generation++;
        ApplyMapSource();
        UpdateKzMap();
        ApplyUpdateIntervals();
        ApplyObsSettings();
        ApplyAppearance(); UpdateLayout(); PlaceWindow();
        var previousDisplay = lastDisplay;
        Tick();
        if (lastDisplay is { } info && ReferenceEquals(info, previousDisplay)) PublishObsFrame(info);
        return null;
    }
    private void SaveSettings()
    {
        try { settings.Save(directory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { tray?.ShowBalloonTip(3000, "ZE 奖励悬浮窗", "设置保存失败：" + ex.Message, Forms.ToolTipIcon.Warning); }
    }
    public void RefreshRewards() { rewards.Invalidate(); Tick(); }
    public void Quit()
    {
        quitting = true; timer.Stop(); SaveSettings(); settingsWindow?.Close(); Close(); Application.Current.Shutdown();
    }

    // Render the application's own visual tree for layout QA; no desktop or other application is captured.
    internal static void SaveVisual(FrameworkElement element, string path, Size size)
    {
        using var file = File.Create(path);
        RenderVisual(element, file, size);
    }

    private static void RenderVisual(FrameworkElement element, Stream output, Size size)
    {
        var margin = element.Margin;
        element.Margin = new Thickness(0);
        element.Measure(size);
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(output);
        element.Margin = margin;
    }
    internal void RenderPreviews(string output)
    {
        Directory.CreateDirectory(output);
        ApplyAppearance();
        Render(RewardCard.Sample);
        SaveVisual(card.Element, Path.Combine(output, "reward-preview.png"), new Size(double.PositiveInfinity, double.PositiveInfinity));
        var map = RewardCard.Sample.Map;
        var parameters = MapParameterWindow.CreateCard(map, MapParameterRepository.Local(map, "演示"), settings.MapParametersHotkey, settings.MapParametersAppearance);
        SaveVisual(parameters, Path.Combine(output, "map-parameters.png"), new Size(double.PositiveInfinity, double.PositiveInfinity));
        var moving = MapParameterWindow.CreateCard(map, MapParameterRepository.Local(map, "演示"), settings.MapParametersHotkey,
            settings.MapParametersAppearance, settings.MoveMapParametersHotkey);
        SaveVisual(moving, Path.Combine(output, "map-parameters-move.png"), new Size(double.PositiveInfinity, double.PositiveInfinity));
        var template = MapParameterWindow.CreateCard("ze_example", MapParameterRepository.Local("ze_example", "未匹配"), settings.MapParametersHotkey, settings.MapParametersAppearance);
        SaveVisual(template, Path.Combine(output, "map-template.png"), new Size(double.PositiveInfinity, double.PositiveInfinity));
        Render(DisplayInfo.Resolve(BroadcastReader.Parse("地图: fys_lobby_liyue"), null));
        SaveVisual(card.Element, Path.Combine(output, "unavailable-preview.png"), new Size(double.PositiveInfinity, double.PositiveInfinity));
        var settingsPreview = new SettingsWindow(() => settings, (_, _) => null, () => { }, () => { }, () => { }, _ => { });
        settingsPreview.UpdateStatistics(statistics);
        var layout = (FrameworkElement)settingsPreview.Content;
        var settingsSize = new Size(1180, 750);
        layout.Width = settingsSize.Width;
        layout.Height = settingsSize.Height;
        for (int i = 0; i < settingsPreview.PageCount; i++)
        {
            settingsPreview.SelectPreviewTab(i);
            SaveVisual(layout, Path.Combine(output, "settings-tab-" + i + ".png"), settingsSize);
        }
        settingsPreview.PreviewRoundDetails();
        SaveVisual(layout, Path.Combine(output, "settings-ze-rounds.png"), settingsSize);
        settingsPreview.PreviewParameterAppearance();
        SaveVisual(layout, Path.Combine(output, "settings-parameters.png"), settingsSize);
        settingsPreview.PreviewParameterFields();
        SaveVisual(layout, Path.Combine(output, "settings-parameter-fields.png"), settingsSize);
        settingsPreview.PreviewPlayer(false);
        SaveVisual(layout, Path.Combine(output, "settings-player.png"), settingsSize);
        settingsPreview.PreviewPlayer(true);
        SaveVisual(layout, Path.Combine(output, "settings-player-fields.png"), settingsSize);
        var setup = new GsiSetupDialog(new GsiSetup(GsiStatus.Missing, @"C:\Steam\steamapps\common\Counter-Strike Global Offensive\game\csgo\cfg"), null);
        SaveVisual((FrameworkElement)setup.Content, Path.Combine(output, "gsi-first-install.png"), new Size(514, double.PositiveInfinity));
        var sample = new PlayerCard { MinWidth = 1, MinHeight = 1 };
        sample.Render(PlayerSnapshot.Sample, settings.PlayerAppearance);
        SaveVisual(sample, Path.Combine(output, "player.png"), new Size(double.PositiveInfinity, double.PositiveInfinity));
        rewards.Dispose();
    }

    internal async System.Threading.Tasks.Task SmokeTestAsync(string output)
    {
        await System.Threading.Tasks.Task.Delay(1200);
        var handle = new WindowInteropHelper(this).Handle;
        bool initialLock = settings.Locked;
        bool autoOpened = parameterWindow?.IsVisible == true;
        if (autoOpened) HandleHotkey(4);
        HandleHotkey(4);
        await System.Threading.Tasks.Task.Delay(280);
        var parameterStyles = Native.GetWindowLong(new WindowInteropHelper(parameterWindow!).Handle, -20);
        bool parametersShown = parameterWindow!.IsVisible && parameterWindow.ActualWidth > 0 &&
            (parameterStyles & 0x08000020) == 0x08000020 && settings.Locked == initialLock;
        var popupHandle = new WindowInteropHelper(parameterWindow).Handle;
        var popupOrigin = parameterWindow.PointToScreen(new Point());
        HandleHotkey(5);
        parameterWindow.UpdateLayout();
        bool parameterDrag = parameterWindow.MoveEnabled && !parameterCloseTimer.IsEnabled &&
            (Native.GetWindowLong(popupHandle, -20) & 0x20) == 0 && parameterWindow.PointToScreen(new Point()) == popupOrigin;
        HandleHotkey(5);
        parameterWindow.UpdateLayout();
        parameterDrag &= !parameterWindow.MoveEnabled && (Native.GetWindowLong(popupHandle, -20) & 0x08000020) == 0x08000020 &&
            settings.Locked == initialLock && parameterCloseTimer.IsEnabled == settings.AutoCloseMapParameters;
        HandleHotkey(4);
        await System.Threading.Tasks.Task.Delay(280);
        bool parametersClosed = !parameterWindow.IsVisible && settings.Locked == initialLock;
        if (!initialLock) ToggleLock();
        var lockedStyles = Native.GetWindowLong(handle, -20);
        bool locked = (lockedStyles & 0x20) != 0 && (lockedStyles & 0x08000000) != 0;
        var originalDisplay = lastDisplay;
        Render(RewardCard.Sample);
        var rewardBounds = WindowBounds();
        var unavailable = DisplayInfo.Resolve(BroadcastReader.Invalid("测试不可用状态"), null);
        Render(unavailable);
        var unavailableBounds = WindowBounds();
        ToggleLock();
        bool unlocked = (Native.GetWindowLong(handle, -20) & 0x20) == 0;
        bool unavailableDragBoundsMatch = unavailableBounds == WindowBounds();
        Render(RewardCard.Sample);
        bool rewardDragBoundsMatch = rewardBounds == WindowBounds();
        if (originalDisplay is not null) Render(originalDisplay);
        bool missingFileAction = !inputUnavailable || card.FileActionVisible;
        bool crosshairHidden = crosshairWindow is null;
        var screen = Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds;
        HandleHotkey(6);
        await System.Threading.Tasks.Task.Delay(120);
        var sight = crosshairWindow!;
        bool centered = CheckSight(new CrosshairAppearance());
        bool calibrated = CheckSight(new CrosshairAppearance { Shape = CrosshairShape.Dot, Size = 5, OffsetX = -7, OffsetY = 5 })
            && CheckSight(new CrosshairAppearance { Shape = CrosshairShape.Dot, Size = 5 });
        sight.Update(settings.Crosshair);

        bool CheckSight(CrosshairAppearance style)
        {
            sight.Update(style);
            sight.UpdateLayout();
            var view = (CrosshairView)sight.Content;
            var bounds = VisualTreeHelper.GetDrawing(view).Bounds;
            var origin = view.PointToScreen(new Point());
            var dpi = VisualTreeHelper.GetDpi(view);
            return !bounds.IsEmpty &&
                Math.Abs(origin.X + (bounds.X + bounds.Width / 2) * dpi.DpiScaleX - screen.Left - screen.Width / 2d - style.OffsetX) < 0.01 &&
                Math.Abs(origin.Y + (bounds.Y + bounds.Height / 2) * dpi.DpiScaleY - screen.Top - screen.Height / 2d - style.OffsetY) < 0.01;
        }
        var sightStyles = Native.GetWindowLong(new WindowInteropHelper(sight).Handle, -20);
        bool clickThrough = sight.IsVisible && !sight.IsActive && (sightStyles & 0x08000028) == 0x08000028;
        ToggleVisibility(); bool hidden = !IsVisible;
        bool independent = sight.IsVisible;
        HandleHotkey(6);
        independent &= !IsVisible && !sight.IsVisible && crosshairWindow is null;
        ToggleVisibility(); bool shown = IsVisible;
        var startLeft = Left; var startTop = Top;
        var startPosition = PointToScreen(new Point());
        dragStart = (startPosition + new Vector(10, 10), startPosition);
        MoveDragTo(startPosition + new Vector(35, 35));
        CompleteDrag();
        var persisted = Settings.Load(directory);
        bool moved = PointToScreen(new Point()) == startPosition + new Vector(25, 25) &&
            persisted.Left == Left && persisted.Top == Top && Left != startLeft && Top != startTop;
        var movedBounds = WindowBounds();
        ToggleLock();
        moved &= movedBounds == WindowBounds();
        if (!initialLock) ToggleLock();
        Left = startLeft; Top = startTop; settings.Left = Left; settings.Top = Top;
        var originalSettings = settings.Copy();
        var custom = settings.Copy();
        custom.PollIntervalMilliseconds = 250; custom.RewardRefreshMinutes = 3;
        custom.OverlayFontFamily = "Consolas";
        custom.GlobalTextStyle = new(20, "#ABCDEF", 500);
        custom.FieldTextStyles.Clear();
        custom.FieldTextStyles[OverlayField.RankPasses] = new(Size: 31, Weight: 800);
        custom.FieldTextStyles[OverlayField.Source] = new(Color: "#123456");
        custom.HiddenFields = OverlayField.MapName | OverlayField.RankDamage | OverlayField.Source;
        var applyError = ApplySettings(custom);
        bool intervalsApplied = timer.Interval == TimeSpan.FromMilliseconds(250) && rewards.RefreshInterval == TimeSpan.FromMinutes(3);
        bool fontApplied = card.UsesFont("Consolas");
        Render(new(true, "ze_test", "测试", 1, new(1, 2, 3, 4), "离线缓存", ""));
        bool typographyApplied = card.ShowsCustomTypography();
        bool fieldsHidden = card.ShowsExpectedFields();
        var hiddenSettings = settings.Copy(); hiddenSettings.HiddenFields = OverlayField.All; ApplySettings(hiddenSettings);
        Render(DisplayInfo.Resolve(BroadcastReader.Invalid("测试不可用状态"), null));
        bool unavailableRetained = card.ShowsUnavailableMessage();
        lastDisplay = null;
        ApplySettings(originalSettings);
        OpenSettings();
        bool displayReorders = settingsWindow!.SmokeTestDisplayReorder();
        var report = new { HotkeysRegistered = hotkeys?.RegisteredCount, ParametersAutoOpened = autoOpened,
            CrosshairInitiallyHidden = crosshairHidden, CrosshairCentered = centered, CrosshairCalibrationAndReset = calibrated,
            CrosshairTopmostClickThrough = clickThrough, CrosshairIndependentToggle = independent,
            ParametersShownClickThrough = parametersShown, ParameterMoveAndLock = parameterDrag, ParametersClosed = parametersClosed,
            LockedClickThrough = locked, UnlockedMouse = unlocked, RewardDragBoundsMatch = rewardDragBoundsMatch, UnavailableDragBoundsMatch = unavailableDragBoundsMatch, HideWorks = hidden, ShowWorks = shown, PositionPersists = moved, DisplayReorders = displayReorders, MissingFileActionAvailable = missingFileAction, CustomSettingsAccepted = applyError is null, UpdateIntervalsApplied = intervalsApplied, CustomFontAppliedToTextAndNumbers = fontApplied, TypographyOverridesApplied = typographyApplied, InformationHiddenIndependently = fieldsHidden, UnavailableMessageRetained = unavailableRetained, Display = lastDisplay };
        File.WriteAllText(output, System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        SaveVisual(card.Element, Path.ChangeExtension(output, ".png"), new Size(double.PositiveInfinity, double.PositiveInfinity));
        Quit();

        Rect WindowBounds()
        {
            UpdateLayout();
            return new Rect(PointToScreen(new Point()), PointToScreen(new Point(ActualWidth, ActualHeight)));
        }
    }
}
