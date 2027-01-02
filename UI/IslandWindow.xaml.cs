using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using DynamicIsland.Services;
using Microsoft.Win32;

namespace DynamicIsland.UI;

public partial class IslandWindow : Window
{
    private enum IslandState { Compact, Hover, Notification }

    private static readonly Size CompactSize = new(330, 34);
    private static readonly Size CompactMediaSize = new(300, 34);
    private static readonly Size HubBaseSize = new(548, 492);   // хаб: шапка, плеер/уведомления, Pomodoro, буфер, плитки + полоса листания
    private const double HubWideRowHeight = 72;                 // широкая плитка плеера под рядами, когда слот A занят PiP
    private const int MediaListMaxRows = 3;
    private const double MediaListRowHeight = 60;
    private const double ListHeaderHeight = 36; // строка заголовка списков: «Назад», название, действие
    private const int NotifListMaxRows = 4;
    private const double NotifListRowHeight = 58;
    private const double AudioListRowHeight = 44;
    private const int AudioListMaxRows = 6;
    private static readonly Size NotifSize = new(400, 76);

    private bool _trackToastInFullscreen;
    private bool _calmMotion; // настройка «спокойно» (ApplySettings)
    private static readonly TimeSpan TrackNotificationDuration = TimeSpan.FromSeconds(3);

    private readonly IslandQueue _queue;
    private readonly DispatcherTimer _collapseTimer;
    private readonly DispatcherTimer _expandTimer = new(); // одноразовый: задержка перед разворачиванием
    private int _hoverDelayMs = HoverDelay.DefaultMs;
    private readonly DispatcherTimer _notifTimer;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _minuteTimer;
    private readonly DispatcherTimer _loadTimer;
    private readonly SystemLoad _systemLoad = new();

    private IslandState _state = IslandState.Compact;

    /// <summary>Пилюля развёрнута (наведение или уведомление) — сбрасывать память сейчас нельзя: всё нужное подкачивалось бы заново.</summary>
    public bool IsExpanded => _state != IslandState.Compact;
    private IslandItem? _current;
    private bool _hovered;
    private bool _pendingFinish;
    private double _topOffset = 8;
    private TimeSpan _defaultDuration = TimeSpan.FromSeconds(5);

    private MediaService? _mediaService;
    private readonly TrackToastTracker _trackToast = new();
    private MediaSnapshot? _media;
    private bool _equalizerRunning;
    private readonly ScreenStack _screens = new(); // экраны раскрытой пилюли и кнопка «Назад»

    private NotificationService? _notifService;
    private int _audioRows = 1;
    private AudioOutputService? _audioService;
    private int _notifRows = 1;

    private UIElement? _currentLayer;   // слой, который сейчас виден; остальные — Hidden и не рисуются
    private ClaudeState _claudeState = ClaudeState.None;
    private bool _screenOff;            // монитор погас
    private bool _locked;               // сеанс заблокирован
    private bool _userHidden;           // скрыта горячей клавишей или из трея
    private bool _autoHidden;           // прячется сама: полноэкранное приложение
    private bool _autoShown;            // в полноэкранном пилюлю показали вручную (Alt+I) — до выхода или следующего Alt+I
    private bool AutoActive => _autoHidden && !_autoShown;
    private bool Dormant => _screenOff || _locked || _userHidden || (AutoActive && _state != IslandState.Notification); // пилюлю никто не видит — анимации и опрос не нужны
    private IntPtr _powerNotify;

    private IntPtr _hwnd;
    private IntPtr _winEventHook;
    private Native.WinEventDelegate? _winEventProc; // держим ссылку, чтобы GC не собрал делегат

    public IslandWindow(IslandQueue queue)
    {
        InitializeComponent();
        InitVolumeBars();
        _currentLayer = CompactLayer;
        _queue = queue;
        _queue.ItemAdded += () => Dispatcher.BeginInvoke(new Action(ShowNextIfIdle));

        _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _collapseTimer.Tick += (_, _) =>
        {
            _collapseTimer.Stop();
            if (_hovered) return;
            if (_state == IslandState.Hover) GoCompact();
            else if (_state == IslandState.Notification && _pendingFinish) FinishNotification();
        };

        _expandTimer.Tick += (_, _) => ExpandAfterDelay();

        _notifTimer = new DispatcherTimer();
        _notifTimer.Tick += (_, _) =>
        {
            _notifTimer.Stop();
            if (HoverPolicy.WaitForLeave(_hovered, CursorOverPill())) _pendingFinish = true; // досмотрим, когда курсор уйдёт
            else { _hovered = false; FinishNotification(); }
        };

        // Часы тикают только пока раскрыт режим наведения
        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => UpdateClock();

        // Время в свёрнутой пилюле: один тик в начале каждой минуты
        _minuteTimer = new DispatcherTimer();
        _minuteTimer.Tick += (_, _) => UpdateCompactClock();
        UpdateCompactClock();

        // Загрузка ПК: раз в 2 с и только пока она видна в свёрнутой пилюле
        _loadTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _loadTimer.Tick += (_, _) => UpdateLoad();

        SourceInitialized += OnSourceInitialized;
        Closed += OnClosed;
        App.UsageChanged += OnUsageChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    // ---------- окно и система ----------

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        Native.MakeToolWindowNoActivate(_hwnd);

        // Когда любое окно становится активным (в т.ч. полноэкранное), снова поднимаем пилюлю.
        // Это событие, а не таймер, поэтому в простое нагрузки нет.
        _winEventProc = (_, _, _, _, _, _, _) => Native.SetTopmost(_hwnd);
        _winEventHook = Native.SetWinEventHook(
            Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _winEventProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);

        MinimizeSnapshots.Start(); // TV-176: снимок окна при сворачивании для переключателя
        // Монитор погас — останавливаем анимации и таймеры (событие, а не опрос)
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        _powerNotify = DisplayPower.Register(_hwnd);
        if (_powerNotify == IntPtr.Zero)
            Log.Write($"display power notify not registered (err {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}): no pause when screen is off");

        AttachHub();
        Reposition();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (DisplayPower.TryParse(msg, wParam, lParam) is bool on && _screenOff == on)
        {
            _screenOff = !on;
            OnDormancyChanged();
        }
        return IntPtr.Zero;
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        bool? locked = e.Reason switch
        {
            SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect
                or SessionSwitchReason.RemoteDisconnect => true,
            SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect
                or SessionSwitchReason.RemoteConnect => false,
            _ => null,
        };
        if (locked is not bool l) return;
        if (l) Dispatcher.BeginInvoke(new Action(MinimizeSnapshots.Clear)); // TV-176d: экран заблокирован — снимки окон не держим
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_locked == l) return;
            _locked = l;
            OnDormancyChanged();
        }));
    }

    /// <summary>
    /// Скрыть или показать пилюлю (горячая клавиша, трей). Скрытая — окно не видно, анимации,
    /// опрос загрузки и таймеры стоят, уведомления копятся в очереди.
    /// </summary>
    /// <summary>Пилюля скрыта (вручную или полноэкранным): перехват Win/Alt+Tab (TV-144) в это время снят.</summary>
    public bool IsHiddenForIntercept => _userHidden || _autoHidden;
    public event Action? HiddenStateChanged;

    public void SetUserHidden(bool hidden)
    {
        if (_userHidden == hidden) return;
        _userHidden = hidden;
        HiddenStateChanged?.Invoke();
        if (hidden)
            HideWindowCore();
        else if (!AutoActive || _state == IslandState.Notification)
            ShowWindowCore();
        else
            OnDormancyChanged(); // вернулись из ручного скрытия, но полноэкранное ещё идёт — остаёмся скрыты
        if (!hidden) ShowNextIfIdle(); // накопленные уведомления
    }

    /// <summary>Полноэкранное приложение: пилюля прячется так же, как по Alt+I, но ручное скрытие не трогает.</summary>
    public void SetAutoHidden(bool hidden)
    {
        if (_autoHidden == hidden) return;
        _autoHidden = hidden;
        HiddenStateChanged?.Invoke();
        if (!hidden) _autoShown = false;
        if (_userHidden) return;
        if (hidden)
        {
            if (_state != IslandState.Notification) HideWindowCore(); // иначе спрячется по окончании уведомления
        }
        else
        {
            ShowWindowCore();
            ShowNextIfIdle();
        }
    }

    /// <summary>Alt+I в полноэкранном: пилюля скрыта автоматически — показать её по желанию. true — нажатие обработано.</summary>
    public bool ManualShowInFullscreen()
    {
        if (!AutoActive || _userHidden) return false;
        _autoShown = true;
        ShowWindowCore();
        ShowNextIfIdle();
        return true;
    }

    private void HideWindowCore()
    {
        _hovered = false;
        CancelExpandWait();
        _current = null;
        ResetHud();
        _notifTimer.Stop();
        _collapseTimer.Stop();
        _clockTimer.Stop();
        _pendingFinish = false;
        GoCompact(); // вернёмся сразу в свёрнутом виде
        Hide();
        OnDormancyChanged();
    }

    private void ShowWindowCore()
    {
        if (!IsVisible) Show();
        if (_hwnd != IntPtr.Zero) Native.SetTopmost(_hwnd);
        OnDormancyChanged();
    }

    private void OnDormancyChanged()
    {
        Log.Write(Dormant ? "dormant: animations paused" : "awake: animations resumed");
        if (!Dormant) UpdateCompactClock(); // за время сна минута могла смениться не раз
        RefreshAnimations();
        OnPipChanged(); // PiP прячем, пока пилюлю никто не видит
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _afterResize = null; // закрытое окно не открывает вырезку
        App.UsageChanged -= OnUsageChanged;
        MinimizeSnapshots.Stop();
        DetachHub();
        DetachCapture();
        ClosePicker();
        CloseScreenText();
        DetachWeather();
        DetachLayout();
        DetachVolume();
        DisposeVolumeRestorer();
        _monitor.Dispose();
        DisposePip();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        DisplayPower.Unregister(_powerNotify);
        _powerNotify = IntPtr.Zero;
        if (_winEventHook != IntPtr.Zero)
            Native.UnhookWinEvent(_winEventHook);
        if (_mediaService != null)
            _mediaService.Changed -= OnMediaChanged;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(new Action(Reposition));

    /// <summary>Сверху по центру основного монитора.</summary>
    private void Reposition()
    {
        SetWindowSize(_windowSize.Width, _windowSize.Height);
        if (_hwnd != IntPtr.Zero)
            Native.SetTopmost(_hwnd);
    }

    public void ApplySettings(AppSettings s)
    {
        var alpha = (byte)Math.Round(Math.Clamp(s.Opacity, 0.2, 1.0) * 255);
        // выбранный цвет — тема: и текст, и фон пилюли
        var text = MakeTextBrush(s.TextColor);
        var theme = PillThemes.For(text.Color.R, text.Color.G, text.Color.B);
        _pillDefaultBackground = Frozen(Color.FromArgb(alpha, theme.BgR, theme.BgG, theme.BgB));
        Pill.Background = _coverBackground ?? _pillDefaultBackground; // цвет от обложки главнее темы, пока она есть

        Resources["IslandText"] = text;
        _calmMotion = s.CalmMotion;
        _trackToastInFullscreen = s.TrackToastInFullscreen;
        bool musicAnimChanged = _musicAnim != s.MusicAnimations;
        _musicAnim = s.MusicAnimations;
        if (musicAnimChanged) { UpdateHubMedia(); RefreshAnimations(); }
        Resources["IslandPlayGlyph"] = Frozen(PlayGlyph.For(text.Color.R, text.Color.G, text.Color.B));
        _themeAccent = text;
        SetAccent(_coverAccentBrush ?? _themeAccent);
        LoadTileLayout(s);

        _hoverDelayMs = HoverDelay.Clamp(s.HoverDelayMs);
        if (_hoverDelayMs == 0) CancelExpandWait();
        _topOffset = s.TopOffset;
        _defaultDuration = TimeSpan.FromSeconds(Math.Clamp(s.NotificationSeconds, 2, 30));
        Reposition();
        if (_pipHost != null) RelayoutPip();
    }

    private static SolidColorBrush MakeTextBrush(string? hex)
    {
        Color color = Colors.White;
        try
        {
            if (!string.IsNullOrWhiteSpace(hex))
                color = (Color)ColorConverter.ConvertFromString(hex.Trim());
        }
        catch
        {
            // неверный цвет — оставляем белый
        }
        color.A = 255;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    // ---------- статус Claude ----------

    private static readonly SolidColorBrush ClaudeOrange = Frozen(Color.FromRgb(0xD9, 0x77, 0x57));
    private static readonly SolidColorBrush ClaudeWhite = Frozen(Colors.White);
    private static readonly SolidColorBrush ClaudeBlue = Frozen(Color.FromRgb(0x0A, 0x84, 0xFF));

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private ClaudeStatusService? _claudeService;

    public void AttachClaude(ClaudeStatusService claude)
    {
        _claudeService = claude;
        claude.Changed += SetClaudeState;
        SetClaudeState(claude.State);
    }

    /// <summary>Работает — рыжий мигает; ждёт подтверждения — синий; закончил — белый.</summary>
    private void SetClaudeState(ClaudeState state)
    {
        ClaudeMediaButton.Visibility = state == ClaudeState.None ? Visibility.Collapsed : Visibility.Visible;

        _claudeState = state;
        foreach (var (dot, _) in ClaudeDots())
        {
            dot.Visibility = AnimationPolicy.ClaudeDotVisible(state) ? Visibility.Visible : Visibility.Collapsed;
            dot.Fill = state switch
            {
                ClaudeState.Waiting => ClaudeBlue,
                ClaudeState.Done => ClaudeWhite,
                _ => ClaudeOrange,
            };
        }
        UpdateClaudeBlink();
    }

    private (Ellipse Dot, UIElement Layer)[] ClaudeDots() => new (Ellipse, UIElement)[]
    {
        (ClaudeDot, CompactLayer), (ClaudeDotMedia, CompactMediaLayer),
        (ClaudeDotHover, HubLayer), (ClaudeDotPlayer, MediaLayer),
    };

    private static readonly DoubleAnimation ClaudeBlink = MakeClaudeBlink();

    private static DoubleAnimation MakeClaudeBlink()
    {
        var blink = new DoubleAnimation(1, AnimationPolicy.ClaudeBlinkMinOpacity, TimeSpan.FromMilliseconds(700))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Timeline.SetDesiredFrameRate(blink, 10);
        blink.Freeze();
        return blink;
    }

    private Ellipse? _blinkingDot;

    /// <summary>
    /// Мигает только кружок в видимом слое. Каждый кадр анимации перерисовывает всё прозрачное окно,
    /// поэтому кружки в скрытых слоях и при погасшем экране не анимируем.
    /// </summary>
    private void UpdateClaudeBlink()
    {
        Ellipse? target = null;
        foreach (var (dot, layer) in ClaudeDots())
            if (AnimationPolicy.ClaudeDotBlinks(_claudeState, layer == _currentLayer, Dormant)) target = dot;

        if (target == _blinkingDot) return;
        if (_blinkingDot != null)
        {
            _blinkingDot.BeginAnimation(OpacityProperty, null);
            _blinkingDot.Opacity = 1;
        }
        _blinkingDot = target;
        target?.BeginAnimation(OpacityProperty, ClaudeBlink);
    }

    private void Claude_Click(object sender, RoutedEventArgs e)
    {
        var target = _claudeService?.GetFocusTarget();
        if (target is { } t) ClaudeWindowOpener.Open(t.Hwnd, t.Pids);
        else ClaudeWindowOpener.OpenDesktopApp();
        _claudeService?.DismissDone();
    }

    // ---------- аудиовыход ----------

    public void AttachAudio(AudioOutputService audio)
    {
        _audioService = audio;
        audio.Changed += OnAudioChanged;
        OnAudioChanged(audio.Current);
    }

    private void OnAudioChanged(AudioOutput? current)
    {
        var glyph = current?.Glyph ?? "\uE7F5";
        CompactAudioGlyph.Text = glyph;
        HoverAudioGlyph.Text = glyph;
        var tip = current != null ? $"Аудиовыход: {current.Name}" : "Аудиовыход";
        HoverAudioButton.ToolTip = tip;
        if (_screens.Current == IslandScreen.AudioList && _state == IslandState.Hover)
            _ = RefreshAudioListAsync();
    }

    private async void Audio_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _screens.Open(IslandScreen.AudioList);
            await RefreshAudioListAsync();
        }
        catch (Exception ex) { Log.Write($"audio list failed: {ex.Message}"); }
    }

    private void SoundSettings_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"sound settings failed: {ex.Message}"); }
    }

    private async System.Threading.Tasks.Task RefreshAudioListAsync()
    {
        var outputs = _audioService != null
            ? await _audioService.GetOutputsAsync()
            : Array.Empty<AudioOutput>();

        AudioListPanel.Children.Clear();
        foreach (var o in outputs.Take(AudioListMaxRows))
            AudioListPanel.Children.Add(BuildAudioRow(o));
        if (outputs.Count == 0)
        {
            AudioListPanel.Children.Add(new TextBlock
            {
                Text = "Устройства вывода не найдены",
                FontSize = 13,
                Opacity = 0.6,
                Height = AudioListRowHeight,
                Padding = new Thickness(0, 12, 0, 0),
            });
        }
        _audioRows = Math.Max(1, Math.Min(outputs.Count, AudioListMaxRows));

        if (_screens.Current == IslandScreen.AudioList && _state == IslandState.Hover)
            GoHover();
    }

    private UIElement BuildAudioRow(AudioOutput o)
    {
        var row = new Grid { Height = AudioListRowHeight, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        row.Children.Add(new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(o.IsDefault ? (byte)0x40 : (byte)0x1A, 0xFF, 0xFF, 0xFF)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = o.Glyph,
                FontFamily = icons,
                FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });

        var name = new TextBlock
        {
            Text = o.Name,
            FontSize = 13,
            FontWeight = o.IsDefault ? FontWeights.SemiBold : FontWeights.Normal,
            Opacity = o.IsDefault ? 1 : 0.8,
            Margin = new Thickness(12, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(name, 1);
        row.Children.Add(name);

        if (o.IsDefault)
        {
            var check = new TextBlock
            {
                Text = "\uE73E",
                FontFamily = icons,
                FontSize = 13,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(check, 2);
            row.Children.Add(check);
        }

        row.MouseLeftButtonUp += async (_, e) =>
        {
            e.Handled = true;
            try
            {
                if (!o.IsDefault && _audioService != null)
                {
                    _audioService.SetDefault(o);
                    await RefreshAudioListAsync();
                }
            }
            catch (Exception ex) { Log.Write($"set audio output failed: {ex.Message}"); }
        };
        return row;
    }

    // ---------- музыка ----------

    public void AttachMedia(MediaService media)
    {
        _mediaService = media;
        media.Changed += OnMediaChanged;
    }

    private void OnMediaChanged(MediaSnapshot? snap)
    {
        var prev = _media;
        _media = snap;
        UpdateMediaVisuals();

        // Сменился трек прямо в свёрнутом плеере — эквалайзер снова оживает на 10 с
        if (_equalizerRunning && IsMusicPlaying && prev?.TrackKey != snap?.TrackKey)
        {
            _equalizerRunning = false;
            SetEqualizer(true);
        }

        // Новый трек — короткое уведомление (если пользователь сейчас не смотрит на плеер)
        bool newTrack = _trackToast.IsNew(snap?.Title, snap?.Artist, snap is { IsPlaying: true });
        if (newTrack) Log.Write($"track toast: new, sessions={_mediaService?.Sessions.Count ?? 0}");
        else if (snap is { IsPlaying: true } && _trackToast.Skipped > 0 && (_trackToast.Skipped == 1 || _trackToast.Skipped % 100 == 0))
            Log.Write($"track toast: same track skipped x{_trackToast.Skipped}, sessions={_mediaService?.Sessions.Count ?? 0}"); // повторы тоста того же трека (TV-173)
        if (TrackToastPolicy.ShouldShow(newTrack, _state == IslandState.Hover, AutoActive, _trackToastInFullscreen))
        {
            var appId = snap!.AppId;
            var title = snap.Title;
            _queue.Enqueue(new IslandItem
            {
                AppName = snap.AppName,
                Title = snap.Title,
                Body = snap.Artist,
                Icon = snap.Cover,
                Glyph = "",
                OnClick = () => AppLauncher.Open(appId, title),
                Duration = TrackNotificationDuration,
                Priority = IslandPriority.Low,
            });
            return; // очередь сама переключит состояние
        }

        // Обновляем текущий вид (ширина компакта зависит от того, играет ли музыка)
        if (_state == IslandState.Compact) GoCompact();
        else if (_state == IslandState.Hover) GoHover();
    }

    private void UpdateMediaVisuals()
    {
        var m = _media;
        CompactCoverBrush.ImageSource = m?.Cover;
        ApplyCoverAccent(m?.Cover);
        MediaCoverBrush.ImageSource = m?.Cover;
        MediaApp.Text = m?.AppName ?? "";
        MediaTitle.Text = string.IsNullOrEmpty(m?.Title) ? "Нет названия" : m!.Title;
        MediaArtist.Text = m?.Artist ?? "";
        var marquee = string.IsNullOrEmpty(m?.Artist) ? (m?.Title ?? "") : $"{m!.Artist} — {m.Title}";
        if (marquee != MarqueeText1.Text)
        {
            MarqueeText1.Text = marquee;
            MarqueeText2.Text = marquee;
            if (_marqueeRunning) { _marqueeRunning = false; SetMarquee(true); }
        }
        MediaArtist.Visibility = string.IsNullOrEmpty(m?.Artist) ? Visibility.Collapsed : Visibility.Visible;
        PlayPauseButton.Content = m is { IsPlaying: true } ? "" : "";
        AutomationProperties.SetName(PlayPauseButton, m is { IsPlaying: true } ? "Пауза" : "Воспроизвести");
        PrevButton.IsEnabled = m?.CanPrevious ?? false;
        NextButton.IsEnabled = m?.CanNext ?? false;
        PlayPauseButton.IsEnabled = m?.CanPlayPause ?? false;
        UpdateHubMedia();
        MediaMenuButton.Visibility = HasSeveralSources ? Visibility.Visible : Visibility.Collapsed;
        UpdateProgress();
    }

    private bool HasSeveralSources => (_mediaService?.Sessions.Count ?? 0) > 1;

    private void MediaMenu_Click(object sender, RoutedEventArgs e)
    {
        _screens.Open(IslandScreen.MediaList);
        GoHover();
    }

    /// <summary>Список из трёх последних источников, у каждого свои кнопки.</summary>
    private int BuildMediaList()
    {
        MediaListPanel.Children.Clear();
        var sessions = _mediaService?.Sessions ?? Array.Empty<MediaSnapshot>();
        int rows = 0;
        foreach (var m in sessions)
        {
            if (rows == MediaListMaxRows) break;
            MediaListPanel.Children.Add(BuildMediaRow(m));
            rows++;
        }
        return rows;
    }

    private UIElement BuildMediaRow(MediaSnapshot m)
    {
        var row = new Grid { Height = MediaListRowHeight, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Обложка
        var coverHost = new Grid();
        coverHost.Children.Add(new TextBlock
        {
            Text = "\uE8D6",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 16,
            Opacity = 0.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (m.Cover != null)
        {
            coverHost.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(9),
                Background = new ImageBrush(m.Cover) { Stretch = Stretch.UniformToFill },
            });
        }
        row.Children.Add(new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = coverHost,
        });

        // Название и источник
        var text = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(m.Title) ? "Нет названия" : m.Title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(m.Artist) ? m.AppName : $"{m.Artist} · {m.AppName}",
            FontSize = 11,
            Opacity = 0.6,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        // Кнопки
        var style = (Style)FindResource("IslandButton");
        var appId = m.AppId;
        var key = m.Key;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(MakeButton(style, "\uE892", "MediaRowPrev", "\u041F\u0440\u0435\u0434\u044B\u0434\u0443\u0449\u0438\u0439 \u0442\u0440\u0435\u043A",
            m.CanPrevious, () => _mediaService?.PreviousAsync(key)));
        buttons.Children.Add(MakeButton(style, m.IsPlaying ? "\uE769" : "\uE768", "MediaRowPlayPause",
            m.IsPlaying ? "\u041F\u0430\u0443\u0437\u0430" : "\u0412\u043E\u0441\u043F\u0440\u043E\u0438\u0437\u0432\u0435\u0441\u0442\u0438", m.CanPlayPause, () => _mediaService?.TogglePlayPauseAsync(key)));
        buttons.Children.Add(MakeButton(style, "\uE893", "MediaRowNext", "\u0421\u043B\u0435\u0434\u0443\u044E\u0449\u0438\u0439 \u0442\u0440\u0435\u043A",
            m.CanNext, () => _mediaService?.NextAsync(key)));
        Grid.SetColumn(buttons, 2);
        row.Children.Add(buttons);

        // Клик по строке (не по кнопкам) открывает приложение
        var title = m.Title;
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            AppLauncher.Open(appId, title);
        };
        return row;
    }

    private static Button MakeButton(Style style, string glyph, string automationId, string name, bool enabled,
                                     Func<System.Threading.Tasks.Task?> action)
    {
        var b = new Button { Style = style, Content = glyph, IsEnabled = enabled };
        // Экранный диктор и UI Automation находят кнопку по имени, а не по глифу
        AutomationProperties.SetAutomationId(b, automationId);
        AutomationProperties.SetName(b, name);
        b.Click += async (_, _) =>
        {
            try
            {
                var t = action();
                if (t != null) await t;
            }
            catch (Exception ex) { Log.Write($"media button failed: {ex.Message}"); }
        };
        return b;
    }

    private bool IsMusicPlaying => _media is { IsPlaying: true };

    // ---------- уведомления: счётчик и список ----------

    public void AttachNotifications(NotificationService service)
    {
        _notifService = service;
        service.CountChanged += count =>
        {
            UpdateBadges();
            if (_screens.Current == IslandScreen.NotifList && _state == IslandState.Hover)
                _ = RefreshNotifListAsync();
        };
        UpdateBadges();
    }

    private void UpdateBadges()
    {
        int count = _notifService?.Count ?? 0;
        var text = count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);
        var visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CompactCount.Text = text;
        CompactBadge.Visibility = visibility;
        // Есть уведомления — справа счётчик, нет — загрузка ПК
        UpdateGameText(); // заодно решает, что справа: загрузка ПК, игра или счётчик
        UpdateLoadTimer();
        UpdateProgress();
        HoverBellCount.Text = text;
        HoverBellBadge.Visibility = visibility;
    }

    private void UpdateCompactClock()
    {
        var now = DateTime.Now;
        CompactClock.Text = now.ToString("HH:mm", CultureInfo.CurrentCulture);
        var day = now.ToString("dddd", CultureInfo.CurrentCulture);
        CompactDate.Text = $"{char.ToUpper(day[0], CultureInfo.CurrentCulture)}{day[1..]} {now:dd.MM}";
        // следующий тик — ровно в начале следующей минуты
        _minuteTimer.Interval = TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond)
                                + TimeSpan.FromMilliseconds(50);
        _minuteTimer.Start();
        UpdateGameText();
    }

    private bool LoadVisible => !Dormant && _state == IslandState.Compact && !IsMusicPlaying && (_notifService?.Count ?? 0) == 0 && !GameLoadBlocked;

    private void UpdateLoadTimer()
    {
        if (LoadVisible)
        {
            if (!_loadTimer.IsEnabled)
            {
                UpdateLoad();
                _loadTimer.Start();
            }
        }
        else
        {
            _loadTimer.Stop();
        }
    }

    private void UpdateLoad()
    {
        var (cpu, ram) = _systemLoad.Sample();
        CpuText.Text = $"{cpu:F0}%";
        RamText.Text = $"{ram:F0}%";
    }

    private async void Bell_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _screens.Open(IslandScreen.NotifList);
            await RefreshNotifListAsync();
        }
        catch (Exception ex) { Log.Write($"notification list failed: {ex.Message}"); }
    }

    private void ClearNotifs_Click(object sender, RoutedEventArgs e)
    {
        _notifService?.ClearAll();
        _ = RefreshNotifListAsync();
    }

    private async System.Threading.Tasks.Task RefreshNotifListAsync()
    {
        var entries = _notifService != null
            ? await _notifService.GetRecentAsync(NotifListMaxRows)
            : Array.Empty<NotificationEntry>();

        NotifListPanel.Children.Clear();
        foreach (var entry in entries)
            NotifListPanel.Children.Add(BuildNotifRow(entry));
        if (entries.Count == 0)
        {
            NotifListPanel.Children.Add(new TextBlock
            {
                Text = _notifService?.IsAvailable == true ? "Новых уведомлений нет" : "Системные уведомления недоступны",
                FontSize = 13,
                Opacity = 0.6,
                Height = NotifListRowHeight,
                Padding = new Thickness(0, 18, 0, 0),
            });
        }
        ClearNotifsButton.IsEnabled = entries.Count > 0;
        _notifRows = Math.Max(1, entries.Count);

        if (_screens.Current == IslandScreen.NotifList && _state == IslandState.Hover)
            GoHover();
    }

    private UIElement BuildNotifRow(NotificationEntry n)
    {
        var row = new Grid { Height = NotifListRowHeight, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var iconHost = new Grid();
        iconHost.Children.Add(new TextBlock
        {
            Text = "\uEA8F",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (n.Icon != null)
        {
            iconHost.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(9),
                Background = new ImageBrush(n.Icon) { Stretch = Stretch.UniformToFill },
            });
        }
        row.Children.Add(new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = iconHost,
        });

        var text = new StackPanel { Margin = new Thickness(12, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = $"{n.AppName} · {n.Time.ToLocalTime():HH:mm}",
            FontSize = 11,
            Opacity = 0.6,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock
        {
            Text = n.Title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (!string.IsNullOrEmpty(n.Body))
        {
            text.Children.Add(new TextBlock
            {
                Text = n.Body,
                FontSize = 12,
                Opacity = 0.8,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _notifService?.Open(n);
            _ = RefreshNotifListAsync();
        };
        return row;
    }

    private async void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        try { if (_mediaService != null) await _mediaService.TogglePlayPauseAsync(); }
        catch (Exception ex) { Log.Write($"play/pause failed: {ex.Message}"); }
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        try { if (_mediaService != null) await _mediaService.NextAsync(); }
        catch (Exception ex) { Log.Write($"next track failed: {ex.Message}"); }
    }

    private async void Prev_Click(object sender, RoutedEventArgs e)
    {
        try { if (_mediaService != null) await _mediaService.PreviousAsync(); }
        catch (Exception ex) { Log.Write($"previous track failed: {ex.Message}"); }
    }

    // ---------- мышь ----------

    private void Pill_MouseEnter(object sender, MouseEventArgs e)
    {
        _hovered = true;
        _collapseTimer.Stop();
        if (HoverPolicy.OpenHubOverNotification(_state == IslandState.Notification, _otpActive, _hudActive))
        {
            // обычное уведомление при наведении уступает хабу; оно уже в плитке «Уведомления», очередь покажется после ухода курсора
            _notifTimer.Stop();
            _pendingFinish = false;
            _current = null;
            ResetHud();
            GoHover();
            return;
        }
        if (_state != IslandState.Compact) return;
        if (HoverDelay.IsImmediate(_hoverDelayMs)) { GoHover(); return; }
        // Ждём: пилюля клики не принимает, они идут в окно под ней. Одноразовый таймер, не опрос.
        if (_expandTimer.IsEnabled) return;
        if (_hwnd != IntPtr.Zero) Native.SetClickThrough(_hwnd, true);
        _expandTimer.Interval = TimeSpan.FromMilliseconds(_hoverDelayMs);
        _expandTimer.Start();
    }

    private void CancelExpandWait()
    {
        _expandTimer.Stop();
        if (_hwnd != IntPtr.Zero) Native.SetClickThrough(_hwnd, false);
    }

    /// <summary>TV-164: после смены размера сверяем флаг наведения с реальным курсором (см. HoverPolicy.IsStaleHover).</summary>
    private void DropStaleHover()
    {
        if (!HoverPolicy.IsStaleHover(_hovered, CursorOverPill(), _pipHost != null)) return;
        _hovered = false;
        if (_state == IslandState.Hover) _collapseTimer.Start();
    }

    private bool CursorOverPill()
    {
        try
        {
            if (!Native.TryGetCursor(out int x, out int y)) return false;
            var p = Pill.PointFromScreen(new Point(x, y));
            return p.X >= 0 && p.Y >= 0 && p.X < Pill.ActualWidth && p.Y < Pill.ActualHeight;
        }
        catch (Exception) { return false; }
    }

    private void ExpandAfterDelay()
    {
        CancelExpandWait();
        bool over = CursorOverPill();
        _hovered = over; // во время ожидания события мыши до нас не доходили
        if (HoverDelay.ShouldExpand(over, _state == IslandState.Compact)) GoHover();
    }

    private void Pill_MouseLeave(object sender, MouseEventArgs e)
    {
        _hovered = false;
        if (_state == IslandState.Hover || (_state == IslandState.Notification && _pendingFinish))
            _collapseTimer.Start();
    }

    /// <summary>TV-169: счётчик нажатий на плитки хаба (имя плитки без текста); до обработчиков самих плиток.</summary>
    private void Pill_PreviewUp(object sender, MouseButtonEventArgs e)
    {
        try
        {
            for (var d = e.OriginalSource as DependencyObject; d != null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
                if (d is FrameworkElement { Name: { Length: > 7 } n } && n.StartsWith("Hub", StringComparison.Ordinal) && n.EndsWith("Tile", StringComparison.Ordinal))
                { ((App)Application.Current).UseStats?.Hit("tile:" + n[3..^4]); return; }
        }
        catch (Exception) { }
    }

    private void Pill_Click(object sender, MouseButtonEventArgs e)
    {
        if (TryOtpClick() || TryHudClick()) return;
        if (_state == IslandState.Notification && _current != null)
        {
            var item = _current;
            ((App)Application.Current).UseStats?.Hit("notifclick:" + UsageKey(item.AppName));
            FinishNotification();
            Launch(item);
        }
        else if (_state == IslandState.Hover && _media != null && _screens.Current == IslandScreen.Player)
        {
            // Клик по обложке или названию на экране плеера открывает приложение (кнопки обрабатываются отдельно)
            AppLauncher.Open(_media.AppId, _media.Title);
        }
    }

    private void Pill_RightClick(object sender, MouseButtonEventArgs e) =>
        ((App)Application.Current).OpenSettings();

    private static void Launch(IslandItem item)
    {
        try
        {
            if (item.OnClick != null)
                item.OnClick();
            else if (!string.IsNullOrWhiteSpace(item.LaunchTarget))
                Process.Start(new ProcessStartInfo(item.LaunchTarget) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Write($"launch failed: {ex.Message}");
        }
    }

    // ---------- состояния ----------

    private void GoCompact()
    {
        _state = IslandState.Compact;
        UpdateGameText();
        _screens.Reset();
        ExitHubEdit(); // свернули пилюлю — режим правки закрывается, расстановка сохраняется
        _hubPager.Reset(); // раскрылась снова — с главной страницы
        _clockTimer.Stop();
        if (_currentLayer == HubLayer) { ReleaseCoverBg(); ScheduleHubTrim(); } // хаб закрыт: фон плеера не держим, рабочий набор сбросим через ~10 с (TV-166)
        if (IsMusicPlaying)
        {
            bool fromHub = _currentLayer == HubLayer; // с главной страницы хаба обложка уезжает обратно в мини-значок
            ShowLayer(CompactMediaLayer);
            AnimateTo(CompactMediaSize);
            if (fromHub) MorphCover(false);
        }
        else
        {
            ShowLayer(CompactLayer);
            AnimateTo(CompactSizeNow());
        }
        Dispatcher.BeginInvoke(new Action(ShowNextIfIdle)); // уведомления, что ждали раскрытую пилюлю (TV-165)
    }

    private void GoHover()
    {
        _state = IslandState.Hover;
        // Экран без данных показывать нечем — снимаем его со стека
        if (_media == null || !HasSeveralSources)
            _screens.Remove(IslandScreen.MediaList);
        if (_media == null)
            _screens.Remove(IslandScreen.Player);

        switch (_screens.Current)
        {
            case IslandScreen.ClipList:
                _clockTimer.Stop();
                ShowLayer(ClipListLayer);
                AnimateTo(PanelSize(16 + ListHeaderHeight + _clipRows * ClipRowHeight));
                return;
            case IslandScreen.ScreenTime:
                _clockTimer.Stop();
                ShowLayer(ScreenTimeLayer);
                AnimateTo(PanelSize(_screenTimeHeight));
                return;
            case IslandScreen.Shelf:
                _clockTimer.Stop();
                ShowLayer(ShelfListLayer);
                AnimateTo(PanelSize(16 + ListHeaderHeight + _shelfRows * ShelfRowHeight));
                return;
            case IslandScreen.AudioList:
                _clockTimer.Stop();
                ShowLayer(AudioListLayer);
                AnimateTo(PanelSize(16 + ListHeaderHeight + _audioRows * AudioListRowHeight));
                return;
            case IslandScreen.NotifList:
                _clockTimer.Stop();
                ShowLayer(NotifListLayer);
                AnimateTo(PanelSize(16 + ListHeaderHeight + _notifRows * NotifListRowHeight));
                return;
            case IslandScreen.Commands:
                _clockTimer.Stop();
                int cmdRows = BuildCommandsList();
                ShowLayer(CommandsListLayer);
                AnimateTo(PanelSize(16 + ListHeaderHeight + cmdRows * CommandRowHeight));
                return;
            case IslandScreen.MediaList:
                _clockTimer.Stop();
                int rows = BuildMediaList();
                ShowLayer(MediaListLayer);
                AnimateTo(PanelSize(16 + ListHeaderHeight + rows * MediaListRowHeight));
                return;
            case IslandScreen.Monitor:
                _clockTimer.Stop();
                ShowLayer(MonitorLayer);
                AnimateTo(PanelSize(HubBaseSize.Height));
                return;
            case IslandScreen.Player:
                _clockTimer.Stop();
                ShowLayer(MediaLayer);
                AnimateTo(PanelSize(HubBaseSize.Height));
                return;
        }

        // Главный экран — хаб из плиток
        UpdateClipButtons();
        UpdateShelfTile();
        UpdateClock();
        UpdateScreenTile(); // экранное время: итог за сегодня при показе хаба, не на тике
        UpdateBt(); // заряд: при показе хаба и по событию сервиса, не на каждом тике часов
        RefreshRadios(); // Wi-Fi/Bluetooth: перечитать при показе хаба и по событию радио, без опроса
        ApplyHubSlots();
        RenderHubNotifs();
        RenderHubClip();
        UpdateHubPomodoroRow();
        ApplyHubPage();
        UpdateProgress(); // ход трека в плитке плеера хаба: таймер идёт, пока хаб на экране
        _clockTimer.Start();
        bool fromCompact = _currentLayer == CompactMediaLayer; // обложка едет только из свёрнутой пилюли с музыкой
        ApplyMusicVisuals(_media?.Cover, fade: false); // фон плитки плеера собирается при открытии хаба (после закрытия он отпускается)
        ShowLayer(HubLayer);
        AnimateTo(HubSize());
        if (fromCompact) MorphCover(true);
    }

    /// <summary>«Назад» на вложенном экране: на предыдущий экран, в конце — в хаб.</summary>
    private void Back_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _screens.Back();
            switch (_screens.Current)
            {
                case IslandScreen.NotifList: _ = RefreshNotifListAsync(); break; // сам вызовет GoHover
                case IslandScreen.AudioList: _ = RefreshAudioListAsync(); break;
                case IslandScreen.ClipList: RefreshClipList(); break;
                case IslandScreen.Shelf: RefreshShelfList(); break;
                case IslandScreen.ScreenTime: RefreshScreenTime(); break;
                default: GoHover(); break;
            }
        }
        catch (Exception ex) { Log.Write($"back failed: {ex.Message}"); }
    }

    private void ShowNextIfIdle()
    {
        if (_state != IslandState.Notification && HoverPolicy.CanShowQueued(_state == IslandState.Hover))
            ShowNext();
    }

    private bool ShowNext()
    {
        // Скрытая пилюля уведомления не показывает: они ждут в очереди до возврата («не беспокоить»)
        if (_userHidden) return false;
        if (!_queue.TryDequeue(out var item))
        {
            ScheduleHeld();
            return false;
        }
        if (_autoHidden && !IsVisible) ShowWindowCore(); // полноэкранное: на время уведомления пилюля показывается

        ResetHud();
        Log.Write($"show '{SafeText.Clean(item.AppName, SafeText.MaxAppName)}'"); // заголовок и текст — чужие, в журнал не пишем
        bool wasShowingNotification = _state == IslandState.Notification;
        _current = item;
        _pendingFinish = false;
        _state = IslandState.Notification;
        _clockTimer.Stop();
        _collapseTimer.Stop();

        NotifApp.Text = item.AppName ?? "";
        NotifApp.Visibility = string.IsNullOrEmpty(item.AppName) ? Visibility.Collapsed : Visibility.Visible;
        NotifTitle.Text = item.Title;
        var rep = RepeatText.Badge(item.Repeat);
        NotifRepeatText.Text = rep ?? "";
        NotifRepeat.Visibility = rep == null ? Visibility.Collapsed : Visibility.Visible;
        NotifBody.Text = item.Body ?? "";
        NotifBody.Visibility = string.IsNullOrEmpty(item.Body) ? Visibility.Collapsed : Visibility.Visible;
        NotifIconBrush.ImageSource = item.Icon;
        NotifGlyph.Text = item.Icon == null ? item.Glyph ?? "" : "";
        PlayDoneMark(item.Celebrate);

        if (wasShowingNotification)
            FadeIn(NotifLayer); // следующее уведомление подряд: просто перелистываем контент
        else
            ShowLayer(NotifLayer);

        AnimateTo(NotifSize);

        _notifTimer.Interval = item.Duration ?? _defaultDuration;
        _notifTimer.Start();
        return true;
    }

    private DispatcherTimer? _heldTimer;

    /// <summary>TV-169: в очереди ждут «тихие чаты» — один разовый таймер до конца ближайшей паузы (в простое таймеров нет).</summary>
    private void ScheduleHeld()
    {
        var left = _queue.HoldRemaining();
        if (left == null) return;
        _heldTimer ??= new DispatcherTimer();
        _heldTimer.Stop();
        _heldTimer.Interval = left.Value + TimeSpan.FromMilliseconds(100);
        _heldTimer.Tick -= HeldTick;
        _heldTimer.Tick += HeldTick;
        _heldTimer.Start();
    }

    private void HeldTick(object? sender, EventArgs e)
    {
        _heldTimer?.Stop();
        ShowNextIfIdle();
    }

    /// <summary>Ключ приложения для счётчика: только буквы и цифры из имени (чужая строка), не длиннее 20 знаков.</summary>
    private static string UsageKey(string? app)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in app ?? "")
            if (char.IsAsciiLetterOrDigit(c) && sb.Length < 20) sb.Append(c);
        return sb.Length == 0 ? "app" : sb.ToString();
    }

    private void FinishNotification()
    {
        _notifTimer.Stop();
        _collapseTimer.Stop();
        _pendingFinish = false;
        _current = null;
        ResetHud();

        if (ShowNext())
            return;

        if (ShowPendingOtp()) return; // после самого уведомления — кнопка «Копировать код»

        if (AutoActive && !_userHidden)
        {
            HideWindowCore(); // уведомление показано — снова прячемся за полноэкранным
            return;
        }

        if (_hovered) GoHover();
        else GoCompact();
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        ClockText.Text = now.ToString("HH:mm", CultureInfo.CurrentCulture);
        DateText.Text = now.ToString("ddd, d MMMM", CultureInfo.CurrentCulture);
        HubGreeting.Text = Greeting.For(now.Hour);
        UpdateUsage();
        UpdateHubPomodoro();
    }

    /// <summary>
    /// Лимит подписки Claude в раскрытой пилюле. Без своих таймеров: обновляется вместе с часами (они и так тикают при наведении)
    /// и по событию UsageChanged. Нет свежих данных (null или окно сбросилось) — строка скрыта, а не «0%».
    /// </summary>
    private void UpdateUsage()
    {
        try
        {
            var u = App.Usage?.Fresh(DateTimeOffset.UtcNow);
            var text = u == null ? "нет данных" : UsageLimits.FormatLine(u); // «нет данных» словами, не «0%»
            if (UsageText.Text != text) UsageText.Text = text;
        }
        catch (Exception ex) { Log.Write($"usage ui failed: {ex.Message}"); }
    }

    private void OnUsageChanged(UsageSnapshot? _) => Dispatcher.BeginInvoke(new Action(UpdateUsage));

    // ---------- анимации ----------

    private const double WindowPadX = 24;
    private const double WindowPadY = 12;
    private Size _targetSize;

    /// <summary>Одноразовое действие после текущего ресайза (вырезка после сжатия). Новый ресайз его отменяет.</summary>
    private Action? _afterResize;

    /// <summary>
    /// Анимирует пилюлю к новому размеру. Само окно держим чуть больше пилюли: прозрачное окно Windows
    /// перерисовывает целиком, и чем оно меньше, тем дешевле каждый кадр.
    /// </summary>
    private void AnimateTo(Size size)
    {
        _targetSize = size;
        _afterResize = null;
        if (_pipHost != null) RelayoutPip(); // экран мог смениться при том же размере: миниатюра в хабе или под пилюлей

        // На время анимации окно должно вмещать и старый, и новый размер. «Пружинка» BackEase
        // выходит за цель только при росте; при сжатии хватает текущего размера, и окно не трогаем —
        // раньше оно здесь лишний раз расширялось, и на кадр было видно растянутую пилюлю.
        double w = Math.Max(Pill.ActualWidth, size.Width * 1.08) + WindowPadX;
        double h = Math.Max(Pill.ActualHeight, size.Height * 1.08) + WindowPadY;
        if (w > _windowSize.Width || h > _windowSize.Height)
            SetWindowSize(Math.Max(w, _windowSize.Width), Math.Max(h, _windowSize.Height));

        var motion = MotionPolicy.For(_calmMotion, SystemParameters.ClientAreaAnimation);
        var duration = TimeSpan.FromMilliseconds(motion.DurationMs);
        IEasingFunction ease = motion.Bounces
            ? new BackEase { Amplitude = motion.BounceAmplitude, EasingMode = EasingMode.EaseOut }
            : new SineEase { EasingMode = EasingMode.EaseOut };
        var widthAnim = new DoubleAnimation(size.Width, duration) { EasingFunction = ease };
        widthAnim.Completed += (_, _) =>
        {
            // После анимации ужимаем окно под пилюлю (если за это время не начали новую анимацию)
            if (_targetSize != size) return;
            SetWindowSize(size.Width + WindowPadX, size.Height + WindowPadY);
            var after = _afterResize;
            _afterResize = null;
            after?.Invoke();
            DropStaleHover();
            // Окно сжалось под неподвижным курсором: MouseLeave не придёт — не ждём вслепую (TV-165)
            if (_state == IslandState.Notification && _pendingFinish && !HoverPolicy.WaitForLeave(_hovered, CursorOverPill()))
            {
                _hovered = false;
                FinishNotification();
            }
        };
        Pill.BeginAnimation(WidthProperty, widthAnim);
        Pill.BeginAnimation(HeightProperty, new DoubleAnimation(size.Height, duration) { EasingFunction = ease });
    }

    private Size _windowSize = new(360, 46); // как в XAML

    private void SetWindowSize(double width, double height)
    {
        _windowSize = new Size(Math.Ceiling(width), Math.Ceiling(height));
        // Пилюля по центру сцены, а сцена по центру экрана: окну достаточно дотянуться до правого края пилюли
        double stage = Stage.Width;
        double left = Math.Round((SystemParameters.PrimaryScreenWidth - stage) / 2);
        width = Math.Min(stage, Math.Ceiling(stage / 2 + width / 2));
        height = _windowSize.Height;

        if (_hwnd == IntPtr.Zero)
        {
            Width = width;
            Height = height;
            Left = left;
            Top = _topOffset;
            return;
        }

        // Раздельные Width/Height/Left — это три перемещения окна и кадры, где пилюля сдвинута или растянута
        var dpi = VisualTreeHelper.GetDpi(this);
        Native.MoveResize(_hwnd,
            (int)Math.Round(left * dpi.DpiScaleX), (int)Math.Round(_topOffset * dpi.DpiScaleY),
            (int)Math.Round(width * dpi.DpiScaleX), (int)Math.Round(height * dpi.DpiScaleY));
    }

    /// <summary>Скругление растёт вместе с высотой: пилюля в компакте, «карточка» в раскрытом виде.</summary>
    private void Pill_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Pill.CornerRadius = new CornerRadius(Math.Min(e.NewSize.Height / 2, 24));
        if (_pipHost != null) RelayoutPip();
    }

    private void ShowLayer(UIElement target)
    {
        CancelCoverGhost();
        DepthTransition(_currentLayer, target);
        _currentLayer = target;
        foreach (UIElement layer in new UIElement[] { CompactLayer, CompactMediaLayer, HubLayer, MediaLayer, MediaListLayer, NotifListLayer, AudioListLayer, ClipListLayer, ShelfListLayer, ScreenTimeLayer, CommandsListLayer, MonitorLayer, NotifLayer })
        {
            bool on = layer == target;
            // Кликабельные элементы есть у раскрытых видов; в свёрнутом и в уведомлении клик ловит сама пилюля
            layer.IsHitTestVisible = on && (layer == HubLayer || layer == MediaLayer
                                            || layer == MediaListLayer || layer == NotifListLayer
                                            || layer == AudioListLayer || layer == ClipListLayer || layer == ShelfListLayer || layer == ScreenTimeLayer || layer == CommandsListLayer || layer == MonitorLayer);
            if (on)
            {
                layer.Visibility = Visibility.Visible;
                FadeTo(layer, 1, delayMs: 140, durationMs: 220); // появляемся, когда пилюля уже растёт
            }
            else if (layer.Visibility == Visibility.Visible)
            {
                // Погасший слой прячем: Hidden сохраняет раскладку, но не рисуется
                var hiding = layer;
                FadeTo(layer, 0, delayMs: 0, durationMs: 120,
                       onDone: () => { if (_currentLayer != hiding) hiding.Visibility = Visibility.Hidden; });
            }
        }

        RefreshAnimations();
    }

    /// <summary>Включает постоянные анимации и опрос загрузки только для видимого слоя и включённого экрана.</summary>
    private void RefreshAnimations()
    {
        bool media = AnimationPolicy.MarqueeRuns(_currentLayer == CompactMediaLayer, Dormant);
        UpdateVolumeAttach(); // до эквалайзера: ему нужна привязка к сессии, чтобы читать уровень (TV-166)
        RefreshEqualizer(media && IsMusicPlaying);
        UpdateCoverBreath();
        SetMarquee(media); // остановка (сон, скрытие, другой слой) возвращает строку в начало
        UpdateLoadTimer();
        UpdateProgress();
        UpdateClaudeBlink();
        UpdateMonitorRun();
    }

    /// <summary>
    /// Эквалайзер: каждый кадр перерисовывает всё прозрачное окно, поэтому 10 кадров в секунду, только пока он
    /// виден, и только первые <see cref="EqualizerRunTime"/> после старта трека — дальше полоски застывают.
    /// Заново оживает при новом треке, после паузы и при каждом возврате в свёрнутый плеер.
    /// </summary>
    private void SetEqualizer(bool run)
    {
        if (run == _equalizerRunning) return;
        _equalizerRunning = run;

        var bars = new Rectangle[] { Eq1, Eq2, Eq3, Eq4 };
        var periods = new[] { 420, 310, 520, 370 };
        var frozen = new[] { 0.55, 0.9, 0.45, 0.7 }; // поза после остановки: «играет», но без кадров
        for (int i = 0; i < bars.Length; i++)
        {
            var scale = (ScaleTransform)bars[i].RenderTransform;
            if (run)
            {
                scale.ScaleY = frozen[i]; // базовое значение покажется, когда анимация закончится
                var anim = new DoubleAnimation(0.3, 1.0, TimeSpan.FromMilliseconds(periods[i]))
                {
                    AutoReverse = true,
                    RepeatBehavior = new RepeatBehavior(EqualizerRunTime),
                    FillBehavior = FillBehavior.Stop,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                };
                Timeline.SetDesiredFrameRate(anim, 10);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            }
            else
            {
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleY = 0.35;
            }
        }
    }

    private static readonly TimeSpan EqualizerRunTime = TimeSpan.FromSeconds(10);


    // ---------- полоса прогресса трека ----------

    // Таймер идёт только пока трек играет, раскрытый плеер виден и пилюля не спит; в остальных видах его нет
    private DispatcherTimer? _progressTimer;
    private bool _progressDragging;
    private double _progressFraction;      // доля под курсором при перетаскивании
    private (TimeSpan Position, DateTimeOffset At)? _progressSeek; // цель перемотки: следующий снимок может прийти со старой позицией

    private void UpdateProgress()
    {
        var p = _media?.Progress;
        bool show = p is { HasDuration: true };
        MediaProgress.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        MediaProgress.Cursor = p is { CanSeek: true } ? Cursors.Hand : Cursors.Arrow;
        bool tick = show && TrackProgress.ShouldTick(p!.IsPlaying, _currentLayer == MediaLayer || HubPlayerVisible, Dormant) && !_progressDragging;
        if (tick)
        {
            _progressTimer ??= MakeProgressTimer();
            if (!_progressTimer.IsEnabled) _progressTimer.Start();
        }
        else _progressTimer?.Stop();
        RenderProgress();
    }

    private DispatcherTimer MakeProgressTimer()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) => UpdateProgress(); // заодно сам гасится, когда хаб/плеер ушли
        return t;
    }

    /// <summary>Раскрытый хаб, главная страница: ход трека в плитке плеера тикает только тогда.</summary>
    private bool HubPlayerVisible => _state == IslandState.Hover && _screens.Current == IslandScreen.Main && HubPlayerTile.Visibility == Visibility.Visible;

    private void RenderHubProgress(TrackProgress? p, double f)
    {
        bool show = p is { HasDuration: true } && HubPlayerTile.Visibility == Visibility.Visible;
        HubProgress.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        HubProgress.IsHitTestVisible = show && p!.CanSeek; // перематывать можно только там, где источник это разрешил
        HubProgress.Cursor = HubProgress.IsHitTestVisible ? Cursors.Hand : Cursors.Arrow;
        if (!show) return;
        double w = HubProgressTrack.ActualWidth;
        HubProgressFill.Width = Math.Max(0, f * w);
        HubProgressDot.Margin = new Thickness(Math.Max(0, f * (w - HubProgressDot.Width)), 0, 0, 0);
    }

    private void HubProgressTrack_SizeChanged(object sender, SizeChangedEventArgs e) => RenderProgress();

    private void RenderProgress()
    {
        var p = _media?.Progress;
        RenderHubProgress(p, p is { HasDuration: true } ? (_progressDragging ? _progressFraction : SeekAwareFraction(p)) : 0);
        if (p is not { HasDuration: true } || MediaProgress.Visibility != Visibility.Visible) return;
        double f = _progressDragging ? _progressFraction : SeekAwareFraction(p);
        MediaProgressFill.Width = Math.Max(0, f * MediaProgressTrack.ActualWidth);
        var shown = TimeSpan.FromSeconds(p.Duration.TotalSeconds * f);
        MediaElapsed.Text = TrackProgress.Format(shown);
        MediaTotal.Text = TrackProgress.Format(p.Duration);
    }

    /// <summary>Первые секунды после перемотки показываем цель + ход часов: снимок, пришедший сразу, ещё может нести старую позицию.</summary>
    private double SeekAwareFraction(TrackProgress p)
    {
        var now = DateTimeOffset.UtcNow;
        if (_progressSeek is { } s && now - s.At >= TrackProgress.SeekHold) _progressSeek = null;
        return p.DisplayFraction(now, _progressSeek?.Position, _progressSeek?.At ?? now);
    }

    private void ProgressTrack_SizeChanged(object sender, SizeChangedEventArgs e) => RenderProgress();

    private double FractionAtMouse(MouseEventArgs e)
    {
        double w = MediaProgressTrack.ActualWidth;
        return w <= 0 ? 0 : Math.Clamp(e.GetPosition(MediaProgressTrack).X / w, 0, 1);
    }

    private double FractionAtMouse(MouseEventArgs e, FrameworkElement track)
    {
        double w = track.ActualWidth;
        return w <= 0 ? 0 : Math.Clamp(e.GetPosition(track).X / w, 0, 1);
    }

    private void Progress_Down(object sender, MouseButtonEventArgs e) => BeginSeek(MediaProgress, FractionAtMouse(e), e);

    private void Progress_Move(object sender, MouseEventArgs e)
    {
        if (!_progressDragging) return;
        _progressFraction = FractionAtMouse(e);
        RenderProgress();
    }

    private void Progress_Up(object sender, MouseButtonEventArgs e) => EndSeek(MediaProgress, FractionAtMouse(e), e);

    private void BeginSeek(UIElement host, double fraction, MouseButtonEventArgs e)
    {
        if (_media?.Progress is not { HasDuration: true, CanSeek: true }) return;
        _progressDragging = true;
        _progressFraction = fraction;
        host.CaptureMouse();
        _progressTimer?.Stop();
        RenderProgress();
        e.Handled = true;
    }

    private async void EndSeek(UIElement host, double fraction, MouseButtonEventArgs e)
    {
        if (!_progressDragging) return;
        _progressFraction = fraction;
        _progressDragging = false;
        host.ReleaseMouseCapture();
        e.Handled = true;
        var p = _media?.Progress;
        if (p == null || _mediaService == null) { UpdateProgress(); return; }
        _progressSeek = (TimeSpan.FromSeconds(p.Duration.TotalSeconds * _progressFraction), DateTimeOffset.UtcNow); // показываем цель сразу
        RenderProgress();
        bool ok = false;
        try { ok = await _mediaService.SeekAsync(_media?.Key, p.SeekTarget(_progressFraction)); }
        catch (Exception ex) { Log.Write($"seek: {ex.Message}"); }
        Log.Write($"seek: {_progressFraction:F2} -> {(ok ? "ok" : "refused")}");
        if (!ok) _progressSeek = null; // источник отказал — возвращаем как было
        UpdateProgress();
    }

    // Потеря захвата без отпускания кнопки (окно потеряло фокус): перетаскивание отменено
    private void Progress_Lost(object sender, MouseEventArgs e)
    {
        if (!_progressDragging) return;
        _progressDragging = false;
        UpdateProgress();
    }

    // ---------- цвет пилюли от обложки ----------
    // Считается один раз на смену обложки (уменьшенная копия 16×16), кисти заморожены, анимации нет.

    private ImageSource? _accentFor;
    private SolidColorBrush _themeAccent = Frozen(Colors.White); // цвет текста темы (ApplySettings)
    private SolidColorBrush? _coverAccentBrush;                  // светлый цвет обложки, пока она играет

    /// <summary>Единый акцент активных элементов: ползунки громкости и перемотки, точки страниц хаба.</summary>
    private void SetAccent(Brush accent)
    {
        Resources["IslandAccent"] = accent;
        MediaProgressFill.Background = accent;
        _hubVolume?.SetAccent(accent);
        _playerVolume?.SetAccent(accent);
    }
    private Brush? _pillDefaultBackground; // фон темы (ApplySettings)
    private Brush? _coverBackground;       // фон от обложки, пока она красит пилюлю

    private void ApplyCoverAccent(ImageSource? cover)
    {
        if (ReferenceEquals(cover, _accentFor) && (cover != null || _pillDefaultBackground == null)) return;
        _accentFor = cover;
        _pillDefaultBackground ??= Pill.Background;
        CoverAccent? accent = null;
        try { if (cover is BitmapSource src) accent = CoverAccent.Compute(SamplePixels(src)); }
        catch (Exception ex) { Log.Write($"accent: {ex.Message}"); }

        if (accent is { } a)
        {
            var hi = Frozen(Color.FromRgb(a.HiR, a.HiG, a.HiB));
            Pill.Background = _coverBackground = Frozen(Color.FromArgb(0xEB, a.BgR, a.BgG, a.BgB));
            foreach (var bar in new[] { Eq1, Eq2, Eq3, Eq4 }) bar.Fill = hi;
            _coverAccentBrush = hi;
            SetAccent(hi);
        }
        else
        {
            _coverBackground = null;
            Pill.Background = _pillDefaultBackground;
            foreach (var bar in new[] { Eq1, Eq2, Eq3, Eq4 }) bar.ClearValue(System.Windows.Shapes.Shape.FillProperty);
            _coverAccentBrush = null;
            SetAccent(_themeAccent);
        }
        if (_pipHost != null) RelayoutPip(); // рамка миниатюры в цвет пилюли
    }

    private static byte[] SamplePixels(BitmapSource src)
    {
        int n = CoverAccent.SampleSize;
        var scaled = new TransformedBitmap(src, new ScaleTransform(n / (double)src.PixelWidth, n / (double)src.PixelHeight));
        var conv = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
        var buf = new byte[conv.PixelWidth * conv.PixelHeight * 4];
        conv.CopyPixels(buf, conv.PixelWidth * 4, 0);
        return buf;
    }

    private bool _marqueeRunning;
    private const double MarqueeSpeed = 30;     // пикселей в секунду
    private const double MarqueeGap = 40;       // как у MarqueeText2.Margin

    /// <summary>Бегущая строка в свёрнутом плеере. Крутится, только пока видна и текст не влезает.</summary>
    private void SetMarquee(bool run)
    {
        if (run == _marqueeRunning) return;
        _marqueeRunning = run;
        MarqueeShift.BeginAnimation(TranslateTransform.XProperty, null);
        MarqueeShift.X = AnimationPolicy.MarqueeStoppedOffset; // всегда в начало, а не где застала пауза
        MarqueeText2.Visibility = Visibility.Collapsed;
        MarqueeHost.OpacityMask = null;
        if (!run) return;

        // Ширину области берём из целевого размера: в момент вызова пилюля ещё анимируется
        double available = CompactMediaSize.Width - CompactMediaLayer.Margin.Left - CompactMediaLayer.Margin.Right
                           - MarqueeHost.Margin.Left - MarqueeHost.Margin.Right;
        MarqueeText1.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double textWidth = MarqueeText1.DesiredSize.Width;
        Canvas.SetTop(MarqueePanel, (MarqueeHost.Height - MarqueeText1.DesiredSize.Height) / 2);
        if (textWidth <= available) return;

        MarqueeText2.Visibility = Visibility.Visible;
        var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        fade.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
        fade.GradientStops.Add(new GradientStop(Colors.Black, 0.08));
        fade.GradientStops.Add(new GradientStop(Colors.Black, 0.92));
        fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        fade.Freeze();
        MarqueeHost.OpacityMask = fade;

        // Пауза в начале, затем сдвиг ровно на одну копию: вторая копия встаёт на место первой, шва не видно
        double distance = textWidth + MarqueeGap;
        var scroll = TimeSpan.FromSeconds(distance / MarqueeSpeed);
        var pause = TimeSpan.FromSeconds(1.5);
        // Постоянно, пока виден свёрнутый плеер (по замыслу). Кадров не чаще 30 в секунду:
        // каждый кадр перерисовывает всё прозрачное окно (~1,5 мс CPU).
        var anim = new DoubleAnimationUsingKeyFrames
        {
            RepeatBehavior = RepeatBehavior.Forever, // по замыслу: крутится постоянно, пока видна
        };
        anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(pause)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-distance, KeyTime.FromTimeSpan(pause + scroll)));
        Timeline.SetDesiredFrameRate(anim, 30);
        MarqueeShift.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    private static void FadeIn(UIElement layer)
    {
        var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220));
        layer.BeginAnimation(OpacityProperty, anim);
    }

    private static void FadeTo(UIElement layer, double to, int delayMs, int durationMs, Action? onDone = null)
    {
        double from = layer.Opacity;
        var anim = new DoubleAnimationUsingKeyFrames();
        anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        if (delayMs > 0)
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delayMs))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delayMs + durationMs))));
        if (onDone != null) anim.Completed += (_, _) => onDone();
        layer.BeginAnimation(OpacityProperty, anim);
    }
}
