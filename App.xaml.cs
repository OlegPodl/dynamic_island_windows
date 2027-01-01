using System;
using System.Linq;
using System.Threading;
using System.Windows;
using DynamicIsland.Core;
using DynamicIsland.Services;
using DynamicIsland.UI;

namespace DynamicIsland;

public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private TrayService? _tray;
    private MediaService? _media;
    private NotificationService? _notifications;
    /// <summary>Коды 2FA из уведомлений; экран берёт Current/Offered и зовёт Copy(hwnd).</summary>
    public OtpService? Otp { get; private set; }
    public NotificationHistory? NotificationLog { get; private set; }
    private LocalApiServer? _api;
    private ClaudeStatusService? _claude;
    private AudioOutputService? _audio;
    private SystemHudService? _hud;
    private DownloadAlertsService? _dl;
    private ScreenshotAlertsService? _shots;
    private LockKeysService? _lockKeys;
    private NetworkAlertsService? _net;
    private PowerAlertsService? _powerAlerts;
    private BtBatteryService? _btBattery;
    private RadioService? _radios;
    private ClipboardHistoryService? _clipboard;
    private CaptureIndicatorService? _capture;
    private WeatherService? _weather;
    private KeyboardLayoutService? _layout;
    private IslandWindow? _island;
    private SettingsWindow? _settingsWindow;
    private GlobalHotkey? _hotkey;
    private GlobalHotkey? _textHotkey;
    private GlobalHotkey? _micHotkey, _playHotkey, _nextHotkey, _prevHotkey, _startHotkey, _switcherHotkey;

    /// <summary>«Пуск»-поиск: приложения и файлы. Экран зовёт Start.SearchAsync / Launch / OpenFile.</summary>
    public StartService Start { get; } = new();

    /// <summary>Нажато сочетание «Пуск» — экрану открыть поиск (UI-поток).</summary>
    public event Action? StartRequested;

    /// <summary>Переключатель окон: Snapshot / Activate / Close (см. SwitcherService).</summary>
    public SwitcherService Switcher { get; } = new();

    /// <summary>Нажато сочетание переключателя — экрану показать список окон (UI-поток).</summary>
    public event Action? SwitcherRequested;

    /// <summary>Таймер Pomodoro: пока не запущен, ни потоков, ни таймеров не держит.</summary>
    public PomodoroTimer Pomodoro { get; } = new();

    /// <summary>HUD громкости/микрофона/яркости: подписывайтесь на Shown, приходит в UI-потоке.</summary>
    public SystemHudService? Hud => _hud;
    public DownloadAlertsService? Downloads => _dl;
    /// <summary>Индикатор камеры/микрофона.</summary>
    public CaptureIndicatorService? Capture => _capture;
    /// <summary>Погода.</summary>
    public WeatherService? Weather => _weather;
    /// <summary>HUD смены раскладки.</summary>
    public KeyboardLayoutService? Layout => _layout;
    public ScreenshotAlertsService? Screenshots => _shots;
    public LockKeysService? LockKeys => _lockKeys;

    /// <summary>История буфера обмена. Copy(id) звать ТОЛЬКО из клика пользователя по записи.</summary>
    public ClipboardHistoryService? ClipHistory => _clipboard;

    /// <summary>Подключённые Bluetooth-устройства и их заряд: Devices, Changed (UI-поток).</summary>
    public BtBatteryService? BtBattery => _btBattery;

    /// <summary>Скрыта ли пилюля (горячая клавиша, трей).</summary>
    public PillVisibility Pill { get; } = new();

    public static AppSettings Settings { get; private set; } = new();

    /// <summary>Общая очередь: сюда будут писать все источники (медиа, уведомления, Claude).</summary>
    public static IslandQueue Queue { get; } = new();

    /// <summary>Последний лимит подписки Claude от statusLine; null — данных нет (сессия Claude Code не работает). Окна, которые уже сбросились, UI отбрасывает через Fresh(now).</summary>
    public static UsageSnapshot? Usage { get; private set; }

    /// <summary>Пришёл новый лимит. Вызывается НЕ в UI-потоке: в UI переходить через Dispatcher.</summary>
    public static event Action<UsageSnapshot?>? UsageChanged;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Неожиданная ошибка в UI или забытой задаче не должна ронять пилюлю — пишем в журнал
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write($"unhandled UI exception: {args.Exception}");
            args.Handled = true;
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Write($"unobserved task exception: {args.Exception}");
            args.SetObserved();
        };

        _mutex = new Mutex(true, BenchMode.Scoped(@"Local\DynamicIsland.SingleInstance"), out _ownsMutex);
        if (!_ownsMutex)
        {
            Shutdown();
            return;
        }

        Settings = AppSettings.Load();
        if (Settings.AutoStart)
            AutoStartService.Sync(true); // обновит путь, если exe переместили


        StartMemoryTrim();
        UseStats = new UsageCounter(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(AppSettings.PathFor(BenchMode.IsOn))!, "usage.json"), () => Settings.UsageStatsEnabled);
        _island = new IslandWindow(Queue);
        _island.ApplySettings(Settings);

        _media = new MediaService(Dispatcher);
        _island.AttachMedia(_media);

        _audio = new AudioOutputService(Dispatcher);
        _island.AttachAudio(_audio);
        _island.AttachPip(new PipWatcher());
        _island.AttachGame(Session);

        _island.Show();
        WireSession();
        WireScreenTime();
        WireIntercept();
        ApplyFullscreenHide();
        _ = _media.StartAsync();

        _notifications = new NotificationService(Queue, () => Settings.ShowSystemNotifications);
        Otp = new OtpService(Dispatcher, () => Settings.OfferOtpCodes);
        _notifications.Otp = Otp;
        NotificationLog = new NotificationHistory();
        if (BenchMode.DemoOn) // TV-179: на демо-стенде история уведомлений — выдуманные записи (без id: открыть приложение нельзя)
        {
            NotificationLog.Add("Календарь", "Созвон с командой", "Через 10 минут, переговорная 2");
            NotificationLog.Add("CI", "Сборка готова", "Все 128 тестов прошли");
            NotificationLog.Add("Почта", "Добро пожаловать!", "Спасибо, что попробовали Dynamic Island");
        }
        _notifications.History = NotificationLog;
        _notifications.IsAppMuted = id => NotificationPolicy.IsMuted(id, Settings.MutedNotificationApps);
        _notifications.AppSeen = (id, name) => Dispatcher.BeginInvoke(new Action(() =>
        {
            // список приложений для настроек: только id и имя; сохраняем, лишь когда он изменился
            Settings.KnownNotificationApps ??= new();
            if (NotificationPolicy.Remember(Settings.KnownNotificationApps, id, name)) Settings.Save();
        }));
        _notifications.IsQuiet = (id, name) => Quiet.TryRecord(id, name);
        Pomodoro.Changed += () => Dispatcher.BeginInvoke(new Action(RefreshQuiet)); // по событию таймера, без опроса
        Queue.MergeWindow = () => NotificationPolicy.MergeWindow(Settings.NotificationMergeSeconds);
        Queue.ChatCooldown = () => NotificationPolicy.ChatCooldown(Settings.ChatCooldownSeconds);
        _island.AttachNotifications(_notifications);
        _ = _notifications.StartAsync();

        // Локальный API: хуки Claude Code и уведомления от своих скриптов
        _claude = new ClaudeStatusService();
        _island.AttachClaude(_claude);
        _api = new LocalApiServer();
        _api.MessageReceived += msg => Dispatcher.BeginInvoke(new Action(() => HandleApiMessage(msg)));
        _api.Start();

        // Скрыть/показать: горячая клавиша через WM_HOTKEY в окно пилюли (без хуков клавиатуры)
        Pill.Changed += hidden => _island?.SetUserHidden(hidden);
        _hud = new SystemHudService(Dispatcher);
        _hud.Start(new System.Windows.Interop.WindowInteropHelper(_island).Handle);
        _powerAlerts = new PowerAlertsService(Queue, () => Settings.ShowPowerAlerts, Dispatcher);
        _net = new NetworkAlertsService(Queue, () => Settings.ShowNetworkAlerts, Dispatcher);
        _net.Start();
        _shots = new ScreenshotAlertsService(Queue, Dispatcher);
        _shots.SetEnabled(Settings.ShowScreenshotAlerts);
        _dl = new DownloadAlertsService(Queue, Dispatcher);
        _dl.SetEnabled(Settings.ShowDownloadAlerts);
        _btBattery = new BtBatteryService(Queue, () => Settings.ShowPowerAlerts, Dispatcher, () => Settings.GamepadBatteryEnabled);
        _btBattery.Start();
        _island.AttachBt(_btBattery);
        var radioToggles = new RadioToggles();
        _radios = new RadioService(radioToggles);
        _island.AttachRadios(radioToggles, _radios);
        Pomodoro.Configure(PomodoroLimits.ToSpan(Settings.PomodoroWorkMinutes), PomodoroLimits.ToSpan(Settings.PomodoroBreakMinutes));
        _powerAlerts.Start(new System.Windows.Interop.WindowInteropHelper(_island).Handle);
        _clipboard = new ClipboardHistoryService(Dispatcher, Settings.ClipboardHistorySize);
        _clipboard.Start(new System.Windows.Interop.WindowInteropHelper(_island).Handle, Settings.ClipboardHistoryEnabled);
        _island.AttachClip(_clipboard);
        _island.AttachHud(_hud);
        _island.AttachOtp(Otp!);
        StartRequested += () => _island.OpenStart(Start);
        SwitcherRequested += () => _island.OpenSwitcher(Switcher);
        _island.AttachHistory(NotificationLog!);
        _lockKeys = new LockKeysService(Dispatcher);
        _lockKeys.SetHookFeeds(_hookOn); // хук мог встать раньше
        _lockKeys.Start(new System.Windows.Interop.WindowInteropHelper(_island).Handle, Settings.LockKeysHudEnabled);
        _island.AttachLockKeys(_lockKeys);
        _layout = new KeyboardLayoutService(a => Dispatcher.BeginInvoke(a));
        _island.AttachLayout(_layout);
        _layout.SetEnabled(Settings.KeyboardLayoutHudEnabled);
        _capture = new CaptureIndicatorService(a => Dispatcher.BeginInvoke(a));
        _island.AttachCapture(_capture);
        _capture.SetEnabled(Settings.CaptureIndicatorEnabled);
        _weather = new WeatherService(a => Dispatcher.BeginInvoke(a), location: WindowsLocation.GetAsync);
        _island.AttachWeather(_weather);
        _weather.SetCity(Settings.WeatherCity);
        _weather.SetEnabled(Settings.WeatherEnabled);
        _hotkey = new GlobalHotkey(new System.Windows.Interop.WindowInteropHelper(_island).Handle);
        _hotkey.Pressed += () => { UseStats?.Hit("hotkey:pill"); TogglePill(); };
        // В стендовом режиме Set сам откажет и запишет причину (её покажут настройки)
        _hotkey.Set(HotkeyGesture.Parse(Settings.ToggleHotkey));
        _textHotkey = new GlobalHotkey(new System.Windows.Interop.WindowInteropHelper(_island).Handle, GlobalHotkey.ScreenTextId);
        _textHotkey.Pressed += () => { UseStats?.Hit("hotkey:screentext"); _island?.StartScreenText(); };
        _textHotkey.Set(HotkeyGesture.Parse(Settings.ScreenTextHotkey));
        _micHotkey = new GlobalHotkey(new System.Windows.Interop.WindowInteropHelper(_island).Handle, GlobalHotkey.MicMuteId);
        _micHotkey.Pressed += () => { UseStats?.Hit("hotkey:mic"); try { _hud?.ToggleMicMute(); } catch (Exception ex) { Log.Write($"mic mute failed: {ex.GetType().Name}"); } };
        _micHotkey.Set(HotkeyGesture.Parse(Settings.MicMuteHotkey));
        _startHotkey = new GlobalHotkey(new System.Windows.Interop.WindowInteropHelper(_island).Handle, GlobalHotkey.StartId);
        _startHotkey.Pressed += () => { UseStats?.Hit("hotkey:start"); StartRequested?.Invoke(); };
        _startHotkey.Set(HotkeyGesture.Parse(Settings.StartHotkey));
        _switcherHotkey = new GlobalHotkey(new System.Windows.Interop.WindowInteropHelper(_island).Handle, GlobalHotkey.SwitcherId);
        _switcherHotkey.Pressed += () => { UseStats?.Hit("hotkey:switcher"); SwitcherRequested?.Invoke(); };
        _switcherHotkey.Set(HotkeyGesture.Parse(Settings.SwitcherHotkey));
        _playHotkey = MediaHotkey(GlobalHotkey.PlayPauseId, Settings.PlayPauseHotkey, m => m.TogglePlayPauseAsync());
        _nextHotkey = MediaHotkey(GlobalHotkey.NextTrackId, Settings.NextTrackHotkey, m => m.NextAsync());
        _prevHotkey = MediaHotkey(GlobalHotkey.PrevTrackId, Settings.PrevTrackHotkey, m => m.PreviousAsync());
        if (BenchMode.IsOn) Log.Write("hotkey: bench mode, not registered");

        // Окончание фазы приходит из потока таймера — в UI только через Dispatcher, ошибка не должна ронять пилюлю
        Pomodoro.Completed += phase => Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                var (title, body) = PomodoroView.CompletedText(phase);
                Queue.Enqueue(new IslandItem { AppName = "Pomodoro", Title = title, Body = body, Glyph = "\uE73E", Celebrate = true });
            }
            catch (Exception ex) { Log.Write($"pomodoro completed failed: {ex.Message}"); }
        }));

        _tray = new TrayService(this);
    }

    public void TogglePill()
    {
        if (_island?.ManualShowInFullscreen() == true) return; // в полноэкранном Alt+I сперва показывает пилюлю
        Pill.Toggle();
    }

    private System.Windows.Threading.DispatcherTimer? _trimTimer;
    private DateTime? _lastTrim;

    /// <summary>Через 30 с после старта и потом раз в 15 мин, пока пилюля свёрнута, сбрасываем рабочий набор (см. MemoryTrim).</summary>
    private void StartMemoryTrim()
    {
        _trimTimer = new System.Windows.Threading.DispatcherTimer { Interval = MemoryTrim.AfterStart };
        _trimTimer.Tick += (_, _) =>
        {
            var now = DateTime.UtcNow;
            var due = MemoryTrim.Due(_lastTrim, now, _island?.IsExpanded == true);
            _trimTimer.Interval = MemoryTrim.NextCheck(due);
            if (!due) return;
            _lastTrim = now;
            Interop.WorkingSet.Trim();
        };
        _trimTimer.Start();
    }

    private System.Windows.Threading.DispatcherTimer? _fsTimer;

    /// <summary>пока включено «прятать в полноэкранном» — раз в 2 с спрашиваем систему (и сверяем окно с монитором пилюли); выключено — таймера нет.</summary>
    public void ApplyFullscreenHide()
    {
        if (Settings.QuietDuringFullscreen)
        {
            if (_fsTimer == null)
            {
                _fsTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                _fsTimer.Tick += (_, _) => FullscreenTick();
            }
            FullscreenTick();
            _fsTimer.Start();
        }
        else
        {
            _fsTimer?.Stop();
            _fsDebounce.Reset();
            Session.Reset(DateTime.UtcNow);
            _island?.SetAutoHidden(false);
        }
    }

    private readonly FullscreenDebounce _fsDebounce = new();

    /// <summary>Игровая сессия: ведётся от того же замера полноэкранного, отдельного таймера нет.</summary>
    public GameSession Session { get; } = new();

    /// <summary>Экранное время (TV-139): плеер — по SMTC Playing у приложения окна (без опроса), игра — по активной сессии TV-111.</summary>
    public ScreenTimeService? ScreenTime { get; private set; }

    private void WireScreenTime()
    {
        ScreenTime = new ScreenTimeService(
            exe => _media?.Sessions.ToArray().Any(m => m.IsPlaying && ScreenTimePlayers.Matches(exe, m.AppId)) ?? false,
            pid => Session.Active && Session.Pid == pid);
        Session.SessionStarted += (_, _) => ScreenTime.OnGameStarted();
        Session.SessionEnded += (name, played) => ScreenTime.OnGameEnded(name, played);
        ScreenTime.SetEnabled(Settings.ScreenTimeEnabled);
        _island?.AttachScreenTime(ScreenTime);
    }

    /// <summary>Перехват Win/Alt+Tab (TV-144): хук стоит только при включённом выключателе, показанной пилюле и без игры/полноэкранного.</summary>
    public KeyInterceptService? Intercept { get; private set; }

    /// <summary>Alt+Tab открыт нашим переключателем: следующий/предыдущий/подтвердить/отмена. Подписывается экран переключателя (UI-поток).</summary>
    public event Action<InterceptAction>? SwitcherKey;

    private bool _hookOn;

    private void WireIntercept()
    {
        var pill = _island != null ? new System.Windows.Interop.WindowInteropHelper(_island).Handle : IntPtr.Zero;
        Intercept = new KeyInterceptService(a => Dispatcher.BeginInvoke(a), () => Interop.FullscreenState.Probe(pill, Settings.ShowOverBrowserFullscreen).Hide,
            () => KeyHelperLocator.ExpectedPath(Environment.GetEnvironmentVariable, BenchMode.IsOn, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)));
        Intercept.Requested += a =>
        {
            switch (a)
            {
                case InterceptAction.OpenStart: StartRequested?.Invoke(); break;
                case InterceptAction.OpenSwitcher: SwitcherRequested?.Invoke(); break;
                default: SwitcherKey?.Invoke(a); break;
            }
        };
        // Raw Input и LL-хук в одном процессе несовместимы, когда спереди наше окно: пока хук стоит, Caps/Num идут через него.
        // Поля читаем в момент события: LockKeys создаётся позже
        Intercept.HookChanged += on => { _hookOn = on; _lockKeys?.SetHookFeeds(on); };
        Intercept.LockKey += (vk, isBreak) => _lockKeys?.FeedKey(vk, isBreak);
        if (_island != null) _island.HiddenStateChanged += UpdateIntercept;
        Session.SessionStarted += (_, _) => UpdateIntercept();
        Session.Closed += UpdateIntercept;
        UpdateIntercept();
    }

    /// <summary>Выключатель из настроек.</summary>
    public void SetInterceptEnabled(bool enabled)
    {
        Settings.InterceptWinTabEnabled = enabled;
        UpdateIntercept();
    }

    private void UpdateIntercept()
    {
        if (Intercept == null) return;
        bool want = KeyInterceptPolicy.WantHook(Settings.InterceptWinTabEnabled, _island == null || _island.IsHiddenForIntercept, Session.Active);
        Intercept.SetActive(want);
    }

    private void WireSession()
    {
        Session.SessionStarted += (_, _) => Interop.GameProcess.Open(Session.Pid); // хэндл процесса на время сессии
        Session.Closed += Interop.GameProcess.Close;
    }

    /// <summary>замер полноэкранного на мониторе пилюли; прятать после 2 замеров подряд, переход — в журнал с кодом и окном.</summary>
    private void FullscreenTick()
    {
        if (_island == null) return;
        var p = Interop.FullscreenState.Probe(new System.Windows.Interop.WindowInteropHelper(_island).Handle, Settings.ShowOverBrowserFullscreen);
        bool was = _fsDebounce.Hidden;
        bool hide = _fsDebounce.Next(p.Hide);
        if (hide != was)
            Log.Write(hide
                ? $"fullscreen: hide (state {p.State}, fg {p.Class} {p.Foreground}, monitor {p.Monitor})"
                : $"fullscreen: show (state {p.State})");
        _island.SetAutoHidden(hide);
        // Игровая сессия — только для игры: видео, браузер, IDE на весь экран пилюлю прячут, но «Игра» не запускают (TV-111)
        bool gameHidden = hide && Interop.GameDetector.IsGame(p.State, p.Pid);
        Session.Next(gameHidden, p.Pid, Interop.FullscreenState.GameName, DateTime.UtcNow, Interop.GameProcess.IsAlive);
    }

    /// <summary>Назначенное сейчас сочетание и ошибка последней попытки (для окна настроек).</summary>
    public HotkeyGesture? CurrentHotkey => _hotkey?.Current;
    public string? HotkeyError => _hotkey?.Error;

    /// <summary>Новое сочетание из настроек: null — выключить. Сохраняется в настройках, даже если сейчас занято.</summary>
    public bool SetHotkey(HotkeyGesture? gesture)
    {
        Settings.ToggleHotkey = gesture?.ToString() ?? "";
        return _hotkey?.Set(gesture) ?? false;
    }

    /// <summary>То же для «текста с экрана».</summary>
    public HotkeyGesture? CurrentTextHotkey => _textHotkey?.Current;
    public string? TextHotkeyError => _textHotkey?.Error;

    public bool SetTextHotkey(HotkeyGesture? gesture)
    {
        Settings.ScreenTextHotkey = gesture?.ToString() ?? "";
        return _textHotkey?.Set(gesture) ?? false;
    }

    /// <summary>Сочетание плеера: RegisterHotKey, без хука и опроса. Нет медиа-сессии — молча ничего; ошибка — в журнал только типом.</summary>
    private GlobalHotkey MediaHotkey(int id, string saved, Func<MediaService, System.Threading.Tasks.Task> action)
    {
        var hk = new GlobalHotkey(new System.Windows.Interop.WindowInteropHelper(_island!).Handle, id);
        hk.Pressed += async () =>
        {
            UseStats?.Hit("hotkey:media");
            try { if (_media != null) await action(_media); }
            catch (Exception ex) { Log.Write($"media hotkey failed: {ex.GetType().Name}"); }
        };
        hk.Set(HotkeyGesture.Parse(saved));
        return hk;
    }

    /// <summary>То же для «пауза/плей», «следующий» и «предыдущий трек».</summary>
    public HotkeyGesture? CurrentPlayHotkey => _playHotkey?.Current;
    public string? PlayHotkeyError => _playHotkey?.Error;
    public bool SetPlayHotkey(HotkeyGesture? gesture) { Settings.PlayPauseHotkey = gesture?.ToString() ?? ""; return _playHotkey?.Set(gesture) ?? false; }
    public HotkeyGesture? CurrentNextHotkey => _nextHotkey?.Current;
    public string? NextHotkeyError => _nextHotkey?.Error;
    public bool SetNextHotkey(HotkeyGesture? gesture) { Settings.NextTrackHotkey = gesture?.ToString() ?? ""; return _nextHotkey?.Set(gesture) ?? false; }
    public HotkeyGesture? CurrentPrevHotkey => _prevHotkey?.Current;
    public string? PrevHotkeyError => _prevHotkey?.Error;
    public bool SetPrevHotkey(HotkeyGesture? gesture) { Settings.PrevTrackHotkey = gesture?.ToString() ?? ""; return _prevHotkey?.Set(gesture) ?? false; }

    /// <summary>То же для «микрофон вкл/выкл».</summary>
    public HotkeyGesture? CurrentStartHotkey => _startHotkey?.Current;
    public string? StartHotkeyError => _startHotkey?.Error;

    public bool SetStartHotkey(HotkeyGesture? gesture)
    {
        Settings.StartHotkey = gesture?.ToString() ?? "";
        return _startHotkey?.Set(gesture) ?? false;
    }

    public HotkeyGesture? CurrentSwitcherHotkey => _switcherHotkey?.Current;
    public string? SwitcherHotkeyError => _switcherHotkey?.Error;

    public bool SetSwitcherHotkey(HotkeyGesture? gesture)
    {
        Settings.SwitcherHotkey = gesture?.ToString() ?? "";
        return _switcherHotkey?.Set(gesture) ?? false;
    }

    public HotkeyGesture? CurrentMicHotkey => _micHotkey?.Current;
    public string? MicHotkeyError => _micHotkey?.Error;

    public bool SetMicHotkey(HotkeyGesture? gesture)
    {
        Settings.MicMuteHotkey = gesture?.ToString() ?? "";
        return _micHotkey?.Set(gesture) ?? false;
    }

    /// <summary>Пока окно настроек ловит новое сочетание, старые снимаем, иначе Windows не отдаст их окну.</summary>
    public void SuspendHotkey() { _hotkey?.Suspend(); _textHotkey?.Suspend(); _micHotkey?.Suspend(); _playHotkey?.Suspend(); _nextHotkey?.Suspend(); _prevHotkey?.Suspend(); _startHotkey?.Suspend(); _switcherHotkey?.Suspend(); }
    public void ResumeHotkey() { _hotkey?.Resume(); _textHotkey?.Resume(); _micHotkey?.Resume(); _playHotkey?.Resume(); _nextHotkey?.Resume(); _prevHotkey?.Resume(); _startHotkey?.Resume(); _switcherHotkey?.Resume(); }

    public void OpenSettings()
    {
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(Settings, ApplySettings);
        _settingsWindow.Closed += (_, _) =>
        {
            Settings.Save();
            _settingsWindow = null;
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    public void ApplySettings()
    {
        _island?.ApplySettings(Settings);
        RefreshQuiet(); // флажок «тишина на время Pomodoro» мог измениться
    }

    /// <summary>Тишина Pomodoro: счёт подавленных уведомлений рабочей фазы; после неё — одна сводка.</summary>
    public PomodoroQuiet Quiet { get; } = new();

    private void RefreshQuiet()
    {
        var summary = Quiet.Update(PomodoroQuiet.IsActive(Settings.PomodoroQuiet, Pomodoro.State, Pomodoro.Phase));
        if (summary is { } s)
            Queue.Enqueue(new IslandItem { AppName = "Pomodoro", Title = s.Title, Body = s.Body, Glyph = "" });
    }

    public void ShowTestNotification() => Queue.Enqueue(new IslandItem
    {
        AppName = "Dynamic Island",
        Title = "Тестовое уведомление",
        Body = "Нажмите, чтобы открыть настройки уведомлений Windows",
        Glyph = "",
        LaunchTarget = "ms-settings:notifications",
    });

    private void HandleApiMessage(System.Text.Json.JsonElement msg)
    {
        try
        {
            var type = msg.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (type == "claude" && msg.TryGetProperty("event", out var ev))
            {
                // hwnd и не больше 16 pid — в LocalApiMessages (покрыто тестами)
                var (hwnd, pids) = LocalApiMessages.ToClaudeOrigin(msg);
                _claude?.HandleHook(ev, hwnd, pids);
            }
            else if (type == "usage")
            {
                // Лимит подписки от «statusline»; рамки проверяются здесь заново — канал открыт любому процессу пользователя
                Usage = UsageLimits.FromMessage(msg, DateTimeOffset.UtcNow);
                UsageChanged?.Invoke(Usage);
            }
            else if (type == "notify")
            {
                // Подпись «Скрипт · …», очистка и обрезка длин — в LocalApiMessages (покрыто тестами)
                var item = LocalApiMessages.ToNotifyItem(msg);
                if (item != null) Queue.Enqueue(item);
            }
        }
        catch (Exception ex)
        {
            Log.Write($"api message failed: {ex.Message}");
        }
    }

    public void ExitApp() => Shutdown();

    public UsageCounter? UseStats { get; private set; }

    protected override void OnExit(ExitEventArgs e)
    {
        UseStats?.Dispose();
        Pomodoro.Dispose();
        _hotkey?.Dispose();
        _textHotkey?.Dispose();
        _micHotkey?.Dispose();
        _startHotkey?.Dispose();
        Start.Dispose();
        _switcherHotkey?.Dispose();
        _playHotkey?.Dispose();
        _nextHotkey?.Dispose();
        _prevHotkey?.Dispose();
        _hud?.Dispose();
        _dl?.Dispose();
        _shots?.Dispose();
        _lockKeys?.Dispose();
        _layout?.Dispose();
        ScreenTime?.Dispose();
        Intercept?.Dispose();
        _net?.Dispose();
        _powerAlerts?.Dispose();
        _btBattery?.Dispose();
        _radios?.Dispose();
        _clipboard?.Dispose();
        _capture?.Dispose();
        _weather?.Dispose();
        _tray?.Dispose();
        _media?.Dispose();
        _audio?.Dispose();
        _notifications?.Dispose();
        Otp?.Dispose();
        _api?.Dispose();
        if (_ownsMutex)
            _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
