using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Microsoft.Win32;

namespace DynamicIsland.UI;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action _apply;
    private readonly bool _ready;
    private bool _light;
    private readonly System.Windows.Threading.DispatcherTimer _pomoTick = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _closed; // отложенный Changed после закрытия не должен заново запустить тик
    private bool _capturing; // ждём новое сочетание клавиш

    private static App App => (App)Application.Current;

    public SettingsWindow(AppSettings settings, Action apply)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - 24; // остальное — прокруткой
        SetupSections();
        _settings = settings;
        _apply = apply;

        _light = SettingsTheme.SystemUsesLightTheme();
        SettingsTheme.ApplyBrushes(Resources, _light, SettingsTheme.MicaSupported);
        SourceInitialized += (_, _) =>
        {
            SettingsTheme.ApplyWindowChrome(this, _light, SettingsTheme.MicaSupported);
            // TV-170: на части машин (видеодрайвер) тело обычного окна WPF при аппаратной отрисовке остаётся белым,
            // хотя элементы есть. Окно настроек простое и открывается редко — рисуем программно (пилюля и так программная)
            if (HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.CompositionTarget is { } ct) ct.RenderMode = RenderMode.SoftwareOnly;
        };
        // Тема Windows сменилась, пока окно открыто — перекрашиваемся. Отписка обязательна: событие статическое
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Closed += (_, _) =>
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _closed = true;
            _pomoTick.Stop();
            App.Pomodoro.Changed -= OnPomodoroChanged;
            if (App.Weather is { } w) w.PlaceChanged -= OnPlaceChanged;
            if (_capturing) App.ResumeHotkey();
        };
        Deactivated += (_, _) => { if (_capturing) EndCapture(); };

        OpacitySlider.Value = settings.Opacity;
        TopSlider.Value = settings.TopOffset;
        DurationSlider.Value = settings.NotificationSeconds;
        MergeBox.Text = settings.NotificationMergeSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        ChatCooldownBox.Text = settings.ChatCooldownSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        BuildNotifApps();
        PomodoroQuietBox.IsChecked = settings.PomodoroQuiet;
        CalmMotionBox.IsChecked = settings.CalmMotion;
        MusicAnimBox.IsChecked = settings.MusicAnimations;
        RememberVolumeBox.IsChecked = settings.RememberAppVolume;
        AutoStartBox.IsChecked = settings.AutoStart;
        UsageStatsBox.IsChecked = settings.UsageStatsEnabled;
        SystemNotifBox.IsChecked = settings.ShowSystemNotifications;
        OfferOtpBox.IsChecked = settings.OfferOtpCodes;
        QuietFullscreenBox.IsChecked = settings.QuietDuringFullscreen;
        OverBrowserBox.IsChecked = settings.ShowOverBrowserFullscreen;
        OverBrowserBox.IsEnabled = settings.QuietDuringFullscreen;
        TrackToastFsBox.IsChecked = settings.TrackToastInFullscreen;
        PowerAlertsBox.IsChecked = settings.ShowPowerAlerts;
        GamepadBox.IsChecked = settings.GamepadBatteryEnabled;
        DownloadBox.IsChecked = settings.ShowDownloadAlerts;
        CaptureBox.IsChecked = settings.CaptureIndicatorEnabled;
        WeatherBox.IsChecked = settings.WeatherEnabled;
        WeatherCityBox.Text = settings.WeatherCity ?? "";
        if (App.Weather is { } weather)
        {
            ShowPlace(weather.Place);
            weather.PlaceChanged += OnPlaceChanged;
        }
        ScreenshotBox.IsChecked = settings.ShowScreenshotAlerts;
        LockKeysBox.IsChecked = settings.LockKeysHudEnabled;
        LayoutHudBox.IsChecked = settings.KeyboardLayoutHudEnabled;
        NetworkBox.IsChecked = settings.ShowNetworkAlerts;
        ClipboardBox.IsChecked = settings.ClipboardHistoryEnabled;
        HubClipTextBox.IsChecked = settings.ShowHubClipText;
        ScreenTimeBox.IsChecked = settings.ScreenTimeEnabled;
        InterceptBox.IsChecked = settings.InterceptWinTabEnabled;
        InterceptUipiNote.Text = KeyInterceptService.UipiNote;
        InterceptPrivacyNote.Text = KeyInterceptService.PrivacyNote;
        HelperTitle.Text = KeyHelperUiRules.Title;
        HelperSubtitle.Text = KeyHelperUiRules.Subtitle;
        HelperHint.Text = KeyHelperUiRules.Hint;
        RefreshHelper();
        Activated += (_, _) => RefreshHelper();
        ClipSizeSlider.Value = Math.Clamp(settings.ClipboardHistorySize, 5, 50);
        ClipSizeValue.Text = ((int)ClipSizeSlider.Value).ToString();
        HoverDelaySlider.Value = HoverDelay.Clamp(settings.HoverDelayMs);
        HoverDelayValue.Text = HoverDelay.Format((int)HoverDelaySlider.Value);
        BuildColorSwatches();
        ColorBox.Text = settings.TextColor;

        // Перерисовка раз в секунду только пока окно открыто и таймер идёт; Changed приходит из любого потока
        _pomoTick.Tick += (_, _) => UpdatePomodoro();
        App.Pomodoro.Changed += OnPomodoroChanged;
        UpdatePomodoro();
        RenderPomodoroLengths();

        BuildCommands();

        _ready = true;
        UpdateLabels();
        UpdateHotkeyView();
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            bool light = SettingsTheme.SystemUsesLightTheme();
            // Акцент мог смениться и без смены темы — кисти пересобираем всегда, это дёшево
            _light = light;
            SettingsTheme.ApplyBrushes(Resources, light, SettingsTheme.MicaSupported);
            SettingsTheme.ApplyWindowChrome(this, light, SettingsTheme.MicaSupported);
            if (App.Weather is { } w) ShowPlace(w.Place); // цвет ошибки зависит от темы
        }));
    }

    // ---------- ползунки ----------

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        _settings.Opacity = Math.Round(OpacitySlider.Value, 2);
        _settings.TopOffset = Math.Round(TopSlider.Value);
        _settings.NotificationSeconds = (int)Math.Round(DurationSlider.Value);
        UpdateLabels();
        _apply(); // применяем сразу, сохраняем при закрытии окна
    }

    private void UpdateLabels()
    {
        OpacityValue.Text = $"{Math.Round(_settings.Opacity * 100)}%";
        TopValue.Text = $"{_settings.TopOffset} px";
        DurationValue.Text = $"{_settings.NotificationSeconds} с";
    }

    // ---------- переключатели ----------

    private void UsageStats_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.UsageStatsEnabled = UsageStatsBox.IsChecked == true; // счётчик читает настройку при каждом событии
        if (!_settings.UsageStatsEnabled) ((App)System.Windows.Application.Current).UseStats?.Clear(); // выключили — накопленное стираем
    }

    private void AutoStart_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.AutoStart = AutoStartBox.IsChecked == true;
        AutoStartService.Sync(_settings.AutoStart);
    }

    private void ChatCooldown_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        if (MergeSecondsInput.Parse(ChatCooldownBox.Text) is int n) _settings.ChatCooldownSeconds = n; // читается при каждом показе
        ChatCooldownBox.Text = _settings.ChatCooldownSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private void MergeBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        if (MergeSecondsInput.Parse(MergeBox.Text) is int n) _settings.NotificationMergeSeconds = n; // окно читается при каждом приходе
        MergeBox.Text = _settings.NotificationMergeSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Список приложений с переключателями: включено = не в MutedNotificationApps. Имя — как есть, только текстом.</summary>
    private void BuildNotifApps()
    {
        NotifAppsList.Children.Clear();
        var apps = _settings.KnownNotificationApps;
        NotifAppsHint.Visibility = apps is { Count: > 0 } ? Visibility.Collapsed : Visibility.Visible;
        if (apps == null) return;
        foreach (var app in apps)
        {
            if (app is null) continue;
            var id = app.Id;
            var box = new CheckBox
            {
                Style = (Style)FindResource("ToggleSwitch"),
                IsChecked = !NotificationPolicy.IsMuted(id, _settings.MutedNotificationApps),
            };
            System.Windows.Automation.AutomationProperties.SetName(box, $"Показывать уведомления: {app.Name}");
            box.Checked += (_, _) => SetAppEnabled(id, true);
            box.Unchecked += (_, _) => SetAppEnabled(id, false);
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), LastChildFill = true };
            DockPanel.SetDock(box, Dock.Right);
            row.Children.Add(box);
            var name = new TextBlock { Text = app.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            row.Children.Add(name);
            NotifAppsList.Children.Add(row);
        }
    }

    private void SetAppEnabled(string id, bool enabled)
    {
        if (!_ready) return;
        _settings.MutedNotificationApps = MergeSecondsInput.Toggle(_settings.MutedNotificationApps, id, enabled);
    }

    private void MusicAnim_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.MusicAnimations = MusicAnimBox.IsChecked == true;
        _apply();
    }

    private void RememberVolume_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.RememberAppVolume = RememberVolumeBox.IsChecked == true;
        _apply();
    }

    private void CalmMotion_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.CalmMotion = CalmMotionBox.IsChecked == true;
        _apply();
    }

    private void PomodoroQuiet_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.PomodoroQuiet = PomodoroQuietBox.IsChecked == true;
        _apply(); // сразу: App.ApplySettings -> RefreshQuiet, тишина включается/снимается посреди фазы
    }

    private void SystemNotif_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.ShowSystemNotifications = SystemNotifBox.IsChecked == true;
    }

    private void OfferOtp_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.OfferOtpCodes = OfferOtpBox.IsChecked == true;
    }

    private void PowerAlerts_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.ShowPowerAlerts = PowerAlertsBox.IsChecked == true; // сервис читает настройку при каждом событии
    }

    private void LayoutHud_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.KeyboardLayoutHudEnabled = LayoutHudBox.IsChecked == true;
        try { ((App)Application.Current).Layout?.SetEnabled(_settings.KeyboardLayoutHudEnabled); }
        catch (Exception ex) { Log.Write($"layout toggle failed: {ex.GetType().Name}"); }
    }

    private void LockKeys_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.LockKeysHudEnabled = LockKeysBox.IsChecked == true;
        try { ((App)Application.Current).LockKeys?.SetEnabled(_settings.LockKeysHudEnabled); }
        catch (Exception ex) { Log.Write($"lockkeys toggle failed: {ex.GetType().Name}"); }
    }

    private void Network_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.ShowNetworkAlerts = NetworkBox.IsChecked == true; // сервис читает настройку на лету
    }

    private void Screenshot_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.ShowScreenshotAlerts = ScreenshotBox.IsChecked == true;
        try { ((App)Application.Current).Screenshots?.SetEnabled(_settings.ShowScreenshotAlerts); }
        catch (Exception ex) { Log.Write($"screenshot toggle failed: {ex.GetType().Name}"); }
    }

    private void Download_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.ShowDownloadAlerts = DownloadBox.IsChecked == true;
        try { ((App)Application.Current).Downloads?.SetEnabled(_settings.ShowDownloadAlerts); }
        catch (Exception ex) { Log.Write($"download toggle failed: {ex.GetType().Name}"); }
    }

    private void Capture_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.CaptureIndicatorEnabled = CaptureBox.IsChecked == true;
        try { ((App)Application.Current).Capture?.SetEnabled(_settings.CaptureIndicatorEnabled); }
        catch (Exception ex) { Log.Write($"capture toggle failed: {ex.GetType().Name}"); }
    }

    private void Weather_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.WeatherEnabled = WeatherBox.IsChecked == true;
        try { ((App)Application.Current).Weather?.SetEnabled(_settings.WeatherEnabled); }
        catch (Exception ex) { Log.Write($"weather toggle failed: {ex.GetType().Name}"); }
    }

    // строка под полем «Город». PlaceChanged приходит в UI-потоке; после закрытия окна не трогаем.
    private void OnPlaceChanged(WeatherPlace place)
    {
        if (_closed) return;
        try { ShowPlace(place); }
        catch (Exception ex) { Log.Write($"weather place ui failed: {ex.GetType().Name}"); }
    }

    private void ShowPlace(WeatherPlace place)
    {
        var text = place.Text;
        WeatherPlaceText.Text = text;
        WeatherPlaceText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        WeatherPlaceText.FontWeight = place.IsError ? FontWeights.SemiBold : FontWeights.Normal;
        if (place.IsError) WeatherPlaceText.Foreground = new SolidColorBrush(WeatherView.ErrorColor(_light));
        else WeatherPlaceText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
    }

    // Запасной город словом: применяем по уходу из поля (не на каждую букву — каждый новый город = запрос геокодера). Пусто — нет.
    private void WeatherCity_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.WeatherCity = WeatherView.CleanCity(WeatherCityBox.Text);
        WeatherCityBox.Text = _settings.WeatherCity ?? "";
        try { ((App)Application.Current).Weather?.SetCity(_settings.WeatherCity); }
        catch (Exception ex) { Log.Write($"weather city failed: {ex.GetType().Name}"); }
    }

    private void Gamepad_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.GamepadBatteryEnabled = GamepadBox.IsChecked == true; // сервис читает настройку при каждом опросе
    }

    // Выключение истории очищает её (SetEnabled(false)): хранить то, что больше не ведём, незачем
    private void Clipboard_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.ClipboardHistoryEnabled = ClipboardBox.IsChecked == true;
        try { ((App)Application.Current).ClipHistory?.SetEnabled(_settings.ClipboardHistoryEnabled); }
        catch (Exception ex) { Log.Write($"clipboard toggle failed: {ex.GetType().Name}"); }
    }

    // ---------- разделы и поиск (TV-142) ----------

    private record SectionPage(Button Nav, StackPanel Page, TextBlock Heading);
    private SectionPage[] _sections = Array.Empty<SectionPage>();
    private int _section;
    private (Border Card, StackPanel Page, string Text)[]? _cards;

    private void SetupSections()
    {
        _sections = new[]
        {
            new SectionPage(NavAppearance, PageAppearance, HeadingAppearance),
            new SectionPage(NavPill, PagePill, HeadingPill),
            new SectionPage(NavNotif, PageNotif, HeadingNotif),
            new SectionPage(NavEvents, PageEvents, HeadingEvents),
            new SectionPage(NavHub, PageHub, HeadingHub),
            new SectionPage(NavTools, PageTools, HeadingTools),
            new SectionPage(NavKeys, PageKeys, HeadingKeys),
            new SectionPage(NavSystem, PageSystem, HeadingSystem),
        };
        ShowSection(0);
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && int.TryParse(b.Uid, out var i)) { SearchBox.Clear(); ShowSection(i); }
    }

    private void ShowSection(int index)
    {
        _section = Math.Clamp(index, 0, _sections.Length - 1);
        for (int i = 0; i < _sections.Length; i++)
        {
            bool on = i == _section;
            _sections[i].Page.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            _sections[i].Nav.Tag = on ? "on" : null;
            _sections[i].Nav.Background = Brushes.Transparent;
            _sections[i].Nav.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
        PagesScroll.ScrollToTop();
    }

    /// <summary>Текст карточки для поиска: заголовок и подписи (всё, что пользователь видит как слова). Строится при начале поиска, чтобы был свежий текст кнопок.</summary>
    private static string CardText(DependencyObject root)
    {
        var sb = new System.Text.StringBuilder();
        void Walk(DependencyObject d)
        {
            if (d is TextBlock tb) sb.Append(tb.Text).Append(' ');
            else if (d is ContentControl { Content: string c }) sb.Append(c).Append(' ');
            else if (d is Control ctl) { var n = System.Windows.Automation.AutomationProperties.GetName(ctl); if (!string.IsNullOrEmpty(n)) sb.Append(n).Append(' '); }
            foreach (var child in LogicalTreeHelper.GetChildren(d)) if (child is DependencyObject cd) Walk(cd);
        }
        Walk(root);
        return sb.ToString();
    }

    private void BuildSearchIndex()
    {
        var list = new System.Collections.Generic.List<(Border, StackPanel, string)>();
        foreach (var s in _sections)
            foreach (var child in s.Page.Children)
                if (child is Border card) list.Add((card, s.Page, s.Heading.Text + " " + CardText(card)));
        _cards = list.ToArray();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_sections.Length == 0) return;
        var q = SearchBox.Text;
        SearchPlaceholder.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        bool searching = !SettingsSearch.IsEmpty(q);
        if (!searching)
        {
            // обычный вид: одна страница, все карточки, заголовок страницы
            foreach (var s in _sections) { foreach (UIElement c in s.Page.Children) c.Visibility = Visibility.Visible; SetHeading(s.Heading, false); }
            SearchEmpty.Visibility = Visibility.Collapsed;
            ShowSection(_section);
            return;
        }
        BuildSearchIndex();
        int shown = 0;
        foreach (var s in _sections)
        {
            int inPage = 0;
            foreach (UIElement c in s.Page.Children)
            {
                if (c is Border b)
                {
                    bool hit = Array.Find(_cards!, x => ReferenceEquals(x.Card, b)).Text is { } t && SettingsSearch.Matches(q, t);
                    b.Visibility = hit ? Visibility.Visible : Visibility.Collapsed;
                    if (hit) inPage++;
                }
                else if (!ReferenceEquals(c, s.Heading)) c.Visibility = Visibility.Collapsed; // пояснения страницы при поиске не нужны
            }
            SetHeading(s.Heading, true);
            s.Page.Visibility = inPage > 0 ? Visibility.Visible : Visibility.Collapsed;
            s.Nav.Tag = null;
            s.Nav.FontWeight = FontWeights.Normal;
            shown += inPage;
        }
        SearchEmpty.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
        PagesScroll.ScrollToTop();
    }

    private static void SetHeading(TextBlock heading, bool small)
    {
        heading.FontSize = small ? 12 : 22;
        heading.FontWeight = small ? FontWeights.SemiBold : FontWeights.SemiBold;
        heading.Opacity = small ? 0.65 : 1;
        heading.Margin = small ? new Thickness(2, 10, 0, 6) : new Thickness(2, 0, 0, 12);
        heading.Visibility = Visibility.Visible;
    }

    private void HubClipText_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.ShowHubClipText = HubClipTextBox.IsChecked == true;
        _apply();
    }

    /// <summary>Перехват Win и Alt+Tab (TV-144): выключатель ставит или снимает хук сразу.</summary>
    private void Intercept_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.InterceptWinTabEnabled = InterceptBox.IsChecked == true;
        ((App)Application.Current).SetInterceptEnabled(_settings.InterceptWinTabEnabled);
        _apply();
    }

    private HelperStatus _helperStatus;
    private bool _helperBusy;

    /// <summary>Статус помощника (TV-148): при открытии, возврате в окно и после действия. Быстро, без повышения.</summary>
    private void RefreshHelper()
    {
        _helperStatus = KeyHelperSetup.GetStatus();
        HelperStatusText.Text = KeyHelperUiRules.StatusText(_helperStatus);
        HelperDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, KeyHelperUiRules.IsActive(_helperStatus) ? "Success" : "TextSecondary");
        HelperButton.Content = KeyHelperUiRules.ButtonText(_helperStatus);
        HelperButton.IsEnabled = !_helperBusy;
        InterceptUipiNote.Visibility = KeyHelperUiRules.ShowUipiNote(_helperStatus) ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Helper_Click(object sender, RoutedEventArgs e)
    {
        if (_helperBusy) return;
        bool install = _helperStatus == HelperStatus.NotInstalled;
        _helperBusy = true;
        HelperButton.IsEnabled = false;
        HelperResult.Visibility = Visibility.Collapsed;
        try
        {
            var r = install ? await KeyHelperSetup.InstallAsync() : await KeyHelperSetup.UninstallAsync();
            if (r == SetupResult.Ok) ((App)Application.Current).Intercept?.AttachHelperNow();
            var msg = KeyHelperUiRules.ResultMessage(r, install);
            HelperResult.Text = msg;
            HelperResult.Visibility = msg.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _helperBusy = false; RefreshHelper(); }
    }

    private void ScreenTime_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.ScreenTimeEnabled = ScreenTimeBox.IsChecked == true;
        App.ScreenTime?.SetEnabled(_settings.ScreenTimeEnabled);
        _apply();
    }

    /// <summary>«Очистить…» только открывает подтверждение; журнал стирает «Да, очистить».</summary>
    private void ScreenTimeClear_Click(object sender, RoutedEventArgs e) => ShowScreenTimeConfirm(true);

    private void ScreenTimeClearNo_Click(object sender, RoutedEventArgs e) => ShowScreenTimeConfirm(false);

    private void ScreenTimeClearYes_Click(object sender, RoutedEventArgs e)
    {
        App.ScreenTime?.Clear();
        ShowScreenTimeConfirm(false);
        ScreenTimeClearHint.Text = "Журнал очищен";
    }

    private void ShowScreenTimeConfirm(bool ask)
    {
        ScreenTimeClearConfirm.Visibility = ask ? Visibility.Visible : Visibility.Collapsed;
        ScreenTimeClearButton.Visibility = ask ? Visibility.Collapsed : Visibility.Visible;
        ScreenTimeClearTitle.Text = ask ? "Удалить весь журнал?" : "Очистить статистику";
        ScreenTimeClearHint.Text = ask ? "Это нельзя отменить" : "Удалит весь журнал экранного времени";
    }

    private void HoverDelay_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        _settings.HoverDelayMs = HoverDelay.Clamp((int)Math.Round(HoverDelaySlider.Value));
        HoverDelayValue.Text = HoverDelay.Format(_settings.HoverDelayMs);
        _apply();
    }

    private void ClipSize_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        _settings.ClipboardHistorySize = (int)Math.Round(ClipSizeSlider.Value);
        ClipSizeValue.Text = _settings.ClipboardHistorySize.ToString();
        try { ((App)Application.Current).ClipHistory?.Resize(_settings.ClipboardHistorySize); }
        catch (Exception ex) { Log.Write($"clipboard resize failed: {ex.GetType().Name}"); }
    }

    private void QuietFullscreen_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.QuietDuringFullscreen = QuietFullscreenBox.IsChecked == true;
        OverBrowserBox.IsEnabled = _settings.QuietDuringFullscreen; // без «Тихо» переключать нечего
        ((App)System.Windows.Application.Current).ApplyFullscreenHide();
    }

    private void TrackToastFs_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.TrackToastInFullscreen = TrackToastFsBox.IsChecked == true;
        _apply();
    }

    private void OverBrowser_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.ShowOverBrowserFullscreen = OverBrowserBox.IsChecked == true;
        ((App)System.Windows.Application.Current).ApplyFullscreenHide(); // со следующего замера
    }

    // ---------- лимит подписки ----------
    // statusLine в settings.json Claude Code прописывается ТОЛЬКО по этой кнопке (намеренно): ни при старте, ни из API.

    private void StatusLine_Click(object sender, RoutedEventArgs e)
    {
        int code;
        try { code = ClaudeHooksInstaller.InstallStatusLine(); }
        catch (Exception ex) { Log.Write($"statusLine install failed: {ex.Message}"); code = ClaudeHooksInstaller.Failed; }
        StatusLineHint.Text = StatusLineMessage(code);
    }

    internal static string StatusLineMessage(int code) => code switch
    {
        ClaudeHooksInstaller.Ok => "Готово. Лимит появится в пилюле после следующего ответа Claude Code",
        ClaudeHooksInstaller.HasOtherStatusLine => "В Claude Code уже настроена своя строка статуса — не трогаем",
        ClaudeHooksInstaller.InvalidSettings => "settings.json Claude Code не разобрать — оставлен как есть",
        _ => "Не удалось записать настройки Claude Code — подробности в журнале",
    };

    // ---------- быстрый запуск ----------
    // Run вызывается ТОЛЬКО отсюда, из клика по кнопке команды: ни LocalApi, ни уведомления, ни хуки его не зовут.
    // Тикающих таймеров нет — список читается при открытии окна и по кнопке «Обновить».

    private void BuildCommands()
    {
        CommandsPanel.Children.Clear();
        var list = CommandLauncher.Load();
        CommandsHint.Text = list.Count == 0
            ? "Список пуст: добавьте команды в commands.json рядом с settings.json"
            : "Нажмите на команду, чтобы запустить";
        foreach (var c in list)
        {
            var b = new Button
            {
                Content = c.Title,
                Tag = c.Id,
                Style = (Style)FindResource("FluentButton"),
                Margin = new Thickness(0, 0, 8, 8),
            };
            System.Windows.Automation.AutomationProperties.SetName(b, "Запустить: " + c.Title);
            b.Click += CommandButton_Click;
            CommandsPanel.Children.Add(b);
        }
    }

    private void CommandsReload_Click(object sender, RoutedEventArgs e) => BuildCommands();

    private void CommandButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id } && !CommandLauncher.Run(id))
            CommandsHint.Text = "Не удалось запустить — подробности в журнале";
    }

    // ---------- Pomodoro ----------

    private void OnPomodoroChanged() => Dispatcher.BeginInvoke(new Action(UpdatePomodoro));

    private void UpdatePomodoro()
    {
        if (_closed) return;
        try
        {
            var t = App.Pomodoro;
            var state = t.State;
            PomodoroText.Text = $"{PomodoroView.StateText(state, t.Phase)} · {PomodoroView.FormatRemaining(t.Remaining)}";
            PomodoroMainButton.Content = PomodoroView.MainButtonText(state);
            PomodoroResetButton.IsEnabled = state != PomodoroState.Idle;
            PomodoroLengths.IsEnabled = state == PomodoroState.Idle; // длительности меняем только в простое
            if (state == PomodoroState.Running) { if (!_pomoTick.IsEnabled) _pomoTick.Start(); }
            else _pomoTick.Stop();
        }
        catch (Exception ex) { Log.Write($"pomodoro ui failed: {ex.Message}"); }
    }

    private void PomodoroMain_Click(object sender, RoutedEventArgs e)
    {
        var t = App.Pomodoro;
        switch (t.State)
        {
            case PomodoroState.Running: t.Pause(); break;
            case PomodoroState.Paused: t.Resume(); break;
            default: t.Start(); break;
        }
    }

    private void RenderPomodoroLengths()
    {
        PomoWorkValue.Text = $"{PomodoroLimits.Clamp(_settings.PomodoroWorkMinutes)} мин";
        PomoBreakValue.Text = $"{PomodoroLimits.Clamp(_settings.PomodoroBreakMinutes)} мин";
    }

    // Применяем сразу через Configure и пишем в настройки (на диск — при закрытии окна, как остальные)
    private void PomoLength_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not Button { Tag: string tag } || App.Pomodoro.State != PomodoroState.Idle) return;
            int dir = tag.EndsWith('+') ? 1 : -1;
            if (tag.StartsWith("work", StringComparison.Ordinal))
                _settings.PomodoroWorkMinutes = PomodoroLimits.Step(_settings.PomodoroWorkMinutes, dir);
            else
                _settings.PomodoroBreakMinutes = PomodoroLimits.Step(_settings.PomodoroBreakMinutes, dir);
            App.Pomodoro.Configure(PomodoroLimits.ToSpan(_settings.PomodoroWorkMinutes), PomodoroLimits.ToSpan(_settings.PomodoroBreakMinutes));
            RenderPomodoroLengths();
        }
        catch (Exception ex) { Log.Write($"pomodoro length failed: {ex.GetType().Name}"); }
    }

    private void PomodoroReset_Click(object sender, RoutedEventArgs e) => App.Pomodoro.Cancel();

    private void Test_Click(object sender, RoutedEventArgs e) => App.ShowTestNotification();

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        OpenLogHint.Text = Core.LogOpenHint.Text(Interop.LogOpener.Open());
    }

    // ---------- тема пилюли ----------

    private static SolidColorBrush Solid(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void BuildColorSwatches()
    {
        var style = (Style)FindResource("Swatch");
        foreach (var t in PillThemes.Presets)
        {
            var hex = t.TextHex;
            var swatch = new Button
            {
                Style = style, Content = "Аа", ToolTip = $"{t.Name} {hex}",
                Background = Solid(t.BgR, t.BgG, t.BgB), Foreground = Solid(t.TextR, t.TextG, t.TextB), // образец показывает пару
            };
            AutomationProperties_SetName(swatch, $"Тема пилюли: {t.Name}");
            swatch.Click += (_, _) => ColorBox.Text = hex; // TextChanged применит тему
            ColorPanel.Children.Add(swatch);
        }
    }

    private static void AutomationProperties_SetName(DependencyObject o, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(o, name);

    private void ColorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var text = ColorBox.Text.Trim();
        Color color;
        try
        {
            color = (Color)ColorConverter.ConvertFromString(text.StartsWith('#') ? text : "#" + text);
        }
        catch
        {
            return; // пока не дописан — ничего не меняем
        }
        var theme = PillThemes.For(color.R, color.G, color.B);
        ColorPreview.Background = Solid(theme.BgR, theme.BgG, theme.BgB);
        ColorPreviewText.Foreground = Solid(color.R, color.G, color.B);
        var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        foreach (var child in ColorPanel.Children)
            if (child is Button b)
                b.Tag = b.Foreground is SolidColorBrush sb && sb.Color.R == color.R && sb.Color.G == color.G && sb.Color.B == color.B
                    ? "selected" : null;
        if (!_ready) return;
        _settings.TextColor = hex;
        _apply();
    }

    // ---------- горячая клавиша ----------

    private void HotkeyButton_Click(object sender, RoutedEventArgs e) => BeginCapture(HotkeySlot.Toggle);

    private void TextHotkeyButton_Click(object sender, RoutedEventArgs e) => BeginCapture(HotkeySlot.Text);

    private void MicHotkeyButton_Click(object sender, RoutedEventArgs e) => BeginCapture(HotkeySlot.Mic);

    private void PlayHotkeyButton_Click(object sender, RoutedEventArgs e) => BeginCapture(HotkeySlot.PlayPause);

    private void NextHotkeyButton_Click(object sender, RoutedEventArgs e) => BeginCapture(HotkeySlot.NextTrack);

    private void PrevHotkeyButton_Click(object sender, RoutedEventArgs e) => BeginCapture(HotkeySlot.PrevTrack);

    private void StartHotkeyButton_Click(object sender, RoutedEventArgs e) => BeginCapture(HotkeySlot.Start);

    private void SwitcherHotkeyButton_Click(object sender, RoutedEventArgs e) => BeginCapture(HotkeySlot.Switcher);

    private HotkeySlot _capturingSlot; // какое сочетание ловим: «скрыть пилюлю», «текст с экрана» или «микрофон»

    private Button CaptureButton => ButtonOf(_capturingSlot);

    private Button ButtonOf(HotkeySlot slot) => slot switch { HotkeySlot.Text => TextHotkeyButton, HotkeySlot.Mic => MicHotkeyButton, HotkeySlot.PlayPause => PlayHotkeyButton, HotkeySlot.NextTrack => NextHotkeyButton, HotkeySlot.PrevTrack => PrevHotkeyButton, HotkeySlot.Start => StartHotkeyButton, HotkeySlot.Switcher => SwitcherHotkeyButton, _ => HotkeyButton };

    private TextBlock HintOf(HotkeySlot slot) => slot switch { HotkeySlot.Text => TextHotkeyHint, HotkeySlot.Mic => MicHotkeyHint, HotkeySlot.PlayPause => PlayHotkeyHint, HotkeySlot.NextTrack => NextHotkeyHint, HotkeySlot.PrevTrack => PrevHotkeyHint, HotkeySlot.Start => StartHotkeyHint, HotkeySlot.Switcher => SwitcherHotkeyHint, _ => HotkeyHint };

    private TextBlock StatusOf(HotkeySlot slot) => slot switch { HotkeySlot.Text => TextHotkeyStatus, HotkeySlot.Mic => MicHotkeyStatus, HotkeySlot.PlayPause => PlayHotkeyStatus, HotkeySlot.NextTrack => NextHotkeyStatus, HotkeySlot.PrevTrack => PrevHotkeyStatus, HotkeySlot.Start => StartHotkeyStatus, HotkeySlot.Switcher => SwitcherHotkeyStatus, _ => HotkeyStatus };

    private void BeginCapture(HotkeySlot slot)
    {
        if (_capturing)
        {
            bool same = _capturingSlot == slot;
            EndCapture();
            if (same) return;
        }
        _capturing = true;
        _capturingSlot = slot;
        App.SuspendHotkey(); // иначе Windows перехватит текущее сочетание и окно его не увидит
        CaptureButton.Content = "Нажмите…";
        HintOf(slot).Text = "Сочетание с Ctrl, Alt или Win. Esc — отмена";
        StatusOf(slot).Visibility = Visibility.Collapsed;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_capturing)
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; SearchBox.Focus(); SearchBox.SelectAll(); }
            else if (e.Key == Key.Escape && SearchBox.IsKeyboardFocusWithin && SearchBox.Text.Length > 0) { e.Handled = true; SearchBox.Clear(); }
            return;
        }
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            EndCapture();
            return;
        }

        var mods = PressedModifiers(Keyboard.Modifiers, Keyboard.IsKeyDown);

        if (IsModifierKey(key))
        {
            // Пока зажаты только модификаторы — показываем, что уже набрано
            CaptureButton.Content = mods == HotkeyModifiers.None ? "Нажмите…" : new HotkeyGesture(mods, 0).ToString().Replace("0x00", "…");
            return;
        }

        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (!HotkeyGesture.IsSupportedKey(vk))
        {
            ShowCaptureError("Эту клавишу назначить нельзя — выберите букву, цифру или F1–F24");
            return;
        }

        var gesture = new HotkeyGesture(mods, vk);
        if (!gesture.IsValid)
        {
            ShowCaptureError("Добавьте Ctrl, Alt или Win — иначе клавиша перестанет печатать в других программах");
            return;
        }

        if (TakenByOther(gesture, _capturingSlot)) return; // ловим дальше
        _capturing = false;
        Assign(_capturingSlot, gesture);
    }

    /// <summary>Одно сочетание на два действия не назначить: Windows отдала бы его только первому.</summary>
    private bool TakenByOther(HotkeyGesture gesture, HotkeySlot slot)
    {
        var other = HotkeyConflict.Find(slot, gesture, SavedText);
        if (other == null) return false;
        ShowStatus(StatusOf(slot), $"{gesture} уже назначено на «{other}» — выберите другое", error: true);
        return true;
    }

    /// <summary>Сохранённый текст сочетания каждого действия — для проверки конфликтов по всем шести слотам.</summary>
    private string? SavedText(HotkeySlot slot) => slot switch
    {
        HotkeySlot.Toggle => _settings.ToggleHotkey,
        HotkeySlot.Text => _settings.ScreenTextHotkey,
        HotkeySlot.Mic => _settings.MicMuteHotkey,
        HotkeySlot.PlayPause => _settings.PlayPauseHotkey,
        HotkeySlot.NextTrack => _settings.NextTrackHotkey,
        HotkeySlot.Start => _settings.StartHotkey,
        HotkeySlot.Switcher => _settings.SwitcherHotkey,
        _ => _settings.PrevTrackHotkey,
    };

    private void Assign(HotkeySlot slot, HotkeyGesture? gesture)
    {
        if (slot == HotkeySlot.Text) App.SetTextHotkey(gesture);
        else if (slot == HotkeySlot.Mic) App.SetMicHotkey(gesture);
        else if (slot == HotkeySlot.PlayPause) App.SetPlayHotkey(gesture);
        else if (slot == HotkeySlot.NextTrack) App.SetNextHotkey(gesture);
        else if (slot == HotkeySlot.PrevTrack) App.SetPrevHotkey(gesture);
        else if (slot == HotkeySlot.Start) App.SetStartHotkey(gesture);
        else if (slot == HotkeySlot.Switcher) App.SetSwitcherHotkey(gesture);
        else App.SetHotkey(gesture);
        App.ResumeHotkey(); // остальные сочетания были сняты на время ввода
        UpdateHotkeyView();
    }

    private void ShowCaptureError(string message) =>
        ShowStatus(StatusOf(_capturingSlot), message, error: true);

    /// <summary>Зажатые модификаторы. Win в Keyboard.Modifiers WPF не сообщает — спрашиваем сами клавиши.</summary>
    internal static HotkeyModifiers PressedModifiers(ModifierKeys km, Func<Key, bool> isDown)
    {
        var mods = HotkeyModifiers.None;
        if (km.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Ctrl;
        if (km.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (km.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (km.HasFlag(ModifierKeys.Windows) || isDown(Key.LWin) || isDown(Key.RWin)) mods |= HotkeyModifiers.Win;
        return mods;
    }

    private static bool IsModifierKey(Key k) => k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    private void EndCapture()
    {
        _capturing = false;
        App.ResumeHotkey();
        UpdateHotkeyView();
    }

    private void HotkeyReset_Click(object sender, RoutedEventArgs e) => Reset(HotkeySlot.Toggle, HotkeyGesture.Default);

    private void TextHotkeyReset_Click(object sender, RoutedEventArgs e) => Reset(HotkeySlot.Text, HotkeyGesture.ScreenTextDefault);

    private void MicHotkeyReset_Click(object sender, RoutedEventArgs e) => Reset(HotkeySlot.Mic, HotkeyGesture.MicMuteDefault);

    private void StartHotkeyReset_Click(object sender, RoutedEventArgs e) => Reset(HotkeySlot.Start, HotkeyGesture.StartDefault);

    private void SwitcherHotkeyReset_Click(object sender, RoutedEventArgs e) => Reset(HotkeySlot.Switcher, HotkeyGesture.SwitcherDefault);

    private void Reset(HotkeySlot slot, HotkeyGesture gesture)
    {
        if (_capturing) EndCapture();
        if (!TakenByOther(gesture, slot)) Assign(slot, gesture);
    }

    private void HotkeyOff_Click(object sender, RoutedEventArgs e) => Off(HotkeySlot.Toggle);

    private void TextHotkeyOff_Click(object sender, RoutedEventArgs e) => Off(HotkeySlot.Text);

    private void MicHotkeyOff_Click(object sender, RoutedEventArgs e) => Off(HotkeySlot.Mic);

    private void PlayHotkeyOff_Click(object sender, RoutedEventArgs e) => Off(HotkeySlot.PlayPause);

    private void NextHotkeyOff_Click(object sender, RoutedEventArgs e) => Off(HotkeySlot.NextTrack);

    private void PrevHotkeyOff_Click(object sender, RoutedEventArgs e) => Off(HotkeySlot.PrevTrack);

    private void StartHotkeyOff_Click(object sender, RoutedEventArgs e) => Off(HotkeySlot.Start);

    private void SwitcherHotkeyOff_Click(object sender, RoutedEventArgs e) => Off(HotkeySlot.Switcher);

    private void Off(HotkeySlot slot)
    {
        if (_capturing) EndCapture();
        Assign(slot, null);
    }

    /// <summary>Кнопки показывают сохранённые сочетания; ниже — работают ли они сейчас.</summary>
    private void UpdateHotkeyView()
    {
        HotkeyHint.Text = "Нажмите кнопку справа, затем нужное сочетание";
        TextHotkeyHint.Text = "Выделить область и скопировать текст";
        MicHotkeyHint.Text = "Выключить или включить микрофон по умолчанию";
        PlayHotkeyHint.Text = "Поставить музыку на паузу или продолжить";
        NextHotkeyHint.Text = "Переключить на следующий трек";
        PrevHotkeyHint.Text = "Вернуться к предыдущему треку";
        StartHotkeyHint.Text = "Открыть поиск приложений и файлов";
        SwitcherHotkeyHint.Text = "Список открытых окон, переключение и закрытие";
        ShowHotkey(HotkeyGesture.Parse(_settings.ToggleHotkey), HotkeyGesture.Default, App.CurrentHotkey, App.HotkeyError,
            HotkeyButton, HotkeyOffButton, HotkeyResetButton, HotkeyStatus,
            "Сочетание выключено — скрыть пилюлю можно из меню значка в трее");
        ShowHotkey(HotkeyGesture.Parse(_settings.ScreenTextHotkey), HotkeyGesture.ScreenTextDefault, App.CurrentTextHotkey, App.TextHotkeyError,
            TextHotkeyButton, TextHotkeyOffButton, TextHotkeyResetButton, TextHotkeyStatus,
            "Сочетание выключено — «Текст» есть плиткой в пилюле");
        ShowHotkey(HotkeyGesture.Parse(_settings.MicMuteHotkey), HotkeyGesture.MicMuteDefault, App.CurrentMicHotkey, App.MicHotkeyError,
            MicHotkeyButton, MicHotkeyOffButton, MicHotkeyResetButton, MicHotkeyStatus,
            "Сочетание выключено — микрофон можно выключить в параметрах звука Windows");
        ShowHotkey(HotkeyGesture.Parse(_settings.PlayPauseHotkey), null, App.CurrentPlayHotkey, App.PlayHotkeyError,
            PlayHotkeyButton, PlayHotkeyOffButton, null, PlayHotkeyStatus,
            "Сочетание не задано — пауза есть в раскрытой пилюле и на медиаклавише");
        ShowHotkey(HotkeyGesture.Parse(_settings.NextTrackHotkey), null, App.CurrentNextHotkey, App.NextHotkeyError,
            NextHotkeyButton, NextHotkeyOffButton, null, NextHotkeyStatus,
            "Сочетание не задано — трек можно переключить в раскрытой пилюле");
        ShowHotkey(HotkeyGesture.Parse(_settings.PrevTrackHotkey), null, App.CurrentPrevHotkey, App.PrevHotkeyError,
            PrevHotkeyButton, PrevHotkeyOffButton, null, PrevHotkeyStatus,
            "Сочетание не задано — трек можно переключить в раскрытой пилюле");
        ShowHotkey(HotkeyGesture.Parse(_settings.StartHotkey), HotkeyGesture.StartDefault, App.CurrentStartHotkey, App.StartHotkeyError,
            StartHotkeyButton, StartHotkeyOffButton, StartHotkeyResetButton, StartHotkeyStatus,
            "Сочетание выключено — поиск не откроется");
        ShowHotkey(HotkeyGesture.Parse(_settings.SwitcherHotkey), HotkeyGesture.SwitcherDefault, App.CurrentSwitcherHotkey, App.SwitcherHotkeyError,
            SwitcherHotkeyButton, SwitcherHotkeyOffButton, SwitcherHotkeyResetButton, SwitcherHotkeyStatus,
            "Сочетание выключено — переключатель окон не откроется");
    }

    private void ShowHotkey(HotkeyGesture? saved, HotkeyGesture? standard, HotkeyGesture? current, string? error,
        Button button, Button off, Button? reset, TextBlock status, string offText)
    {
        button.Content = saved?.ToString() ?? "Не задано";
        off.Visibility = saved != null ? Visibility.Visible : Visibility.Collapsed;
        if (reset != null) reset.Visibility = saved == standard ? Visibility.Collapsed : Visibility.Visible;

        if (BenchMode.IsOn)
            ShowStatus(status, $"Стендовый режим ({BenchMode.Variable}=1): сочетание и автозапуск отключены, настройки — во временной папке", error: true);
        else if (saved == null)
            ShowStatus(status, offText, error: false);
        else if (error is { } err)
            ShowStatus(status, $"Не работает: {err}. Выберите другое сочетание", error: true);
        else if (current == saved)
            ShowStatus(status, $"Работает в любом окне: {saved}", error: false, ok: true);
        else
            status.Visibility = Visibility.Collapsed;
    }

    private static void ShowStatus(TextBlock status, string text, bool error, bool ok = false)
    {
        status.Text = (error ? "⚠ " : ok ? "✓ " : "") + text;
        status.SetResourceReference(TextBlock.ForegroundProperty,
            error ? "Danger" : ok ? "Success" : "TextSecondary");
        status.Visibility = Visibility.Visible;
    }
}
