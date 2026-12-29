using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// хаб — главный экран раскрытой пилюли из плиток. Без своих таймеров: часы хаба (1 с) тикают только пока он на экране,
// данные плиток обновляются по событиям и на этом тике.
public partial class IslandWindow
{
    private const double CommandRowHeight = 44;
    private const int CommandMaxRows = 6;
    private PomodoroTimer? _pomodoro;
    private readonly HubPager _hubPager = new();

    private void AttachHub()
    {
        _pomodoro = (Application.Current as App)?.Pomodoro;
        if (_pomodoro != null) _pomodoro.Changed += OnHubPomodoroChanged;
        AttachMonitor();
        AttachHubEdit();
    }

    private void DetachHub()
    {
        if (_pomodoro != null) _pomodoro.Changed -= OnHubPomodoroChanged;
        DetachMonitor();
    }

    /// <summary>
    /// Подэкраны (плеер, списки) — той же ширины и не ниже хаба. Иначе после клика по плитке внизу хаба пилюля ужимается
    /// из-под курсора, курсор оказывается вне её, и она сворачивается.
    /// </summary>
    private Size PanelSize(double contentHeight) => new(HubBaseSize.Width, Math.Max(HubSize().Height, contentHeight));

    private bool HubPipActive => _pipHost is { IsClosing: false };

    /// <summary>Размер хаба: с широкой плиткой плеера, когда слот A занят PiP, а музыка играет (она на главной странице).</summary>
    private Size HubSize()
    {
        bool main = _hubPager.Page == 0;
        double avail = HubAvailableHeight();
        if (!main) return new(HubBaseSize.Width, Math.Min(HubBaseSize.Height, Math.Max(HubSections.ToolsPageMin, avail)));
        var fit = HubFit();
        return new(HubBaseSize.Width, HubBaseSize.Height
            + (HubWideTile.Visibility == Visibility.Visible ? HubWideRowHeight : 0)
            - HubSections.ClipTextShrink(fit.ClipText)
            - (fit.Pomodoro ? 0 : HubSections.PomodoroRowHeight));
    }

    private double HubAvailableHeight() => HubSections.Available(SystemParameters.WorkArea.Height, _topOffset);

    /// <summary>Что из главной страницы хаба влезает в экран (автосжатие по высоте рабочей области).</summary>
    private HubSections.HubFit HubFit() => HubSections.Fit(HubAvailableHeight(),
        HubBaseSize.Height + (HubWideTile.Visibility == Visibility.Visible ? HubWideRowHeight : 0), ShowHubClipText);

    // ---------- страницы хаба ----------

    /// <summary>Показать текущую страницу хаба: видимость страниц, стрелки, точки. Без анимаций и таймеров.</summary>
    private void ApplyHubPage()
    {
        int page = _hubPager.Page;
        HubMainPage.Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
        HubToolsPage.Visibility = page == 1 ? Visibility.Visible : Visibility.Collapsed;
        HubPagePrev.IsEnabled = _hubPager.CanPrev;
        HubPageNext.IsEnabled = _hubPager.CanNext;
        HubPageDot1.Opacity = page == 0 ? 1 : 0.35;
        HubPageDot2.Opacity = page == 1 ? 1 : 0.35;
    }

    private void HubPagePrev_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true; // клик не должен дойти до самой пилюли
        if (_hubPager.Prev()) OnHubPageChanged();
    }

    private void HubPageNext_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_hubPager.Next()) OnHubPageChanged();
    }

    private void OnHubPageChanged()
    {
        try
        {
            ApplyHubPage();
            RefreshHubEdit();
            AnimateTo(HubSize()); // широкая плитка плеера живёт только на главной
            if (_pipHost != null) RelayoutPip(); // миниатюра PiP — в слоте A на главной, иначе под пилюлей
        }
        catch (Exception ex) { Log.Write($"hub page failed: {ex.Message}"); }
    }

    /// <summary>
    /// Слот A: плеер; если активен PiP — миниатюра PiP (окно поверх слота), а плеер уходит в широкую плитку под рядами.
    /// Нет ни того, ни другого — плитка «Ничего не играет». Возвращает true, если высота хаба изменилась.
    /// </summary>
    private bool ApplyHubSlots()
    {
        bool wasWide = HubWideTile.Visibility == Visibility.Visible;
        bool pip = HubPipActive, media = _media != null;
        bool notifs = !pip && (!media || _hubNotifPage); // уведомления — вторая страница слота; без музыки — на месте плеера
        HubPlayerTile.Visibility = media && !pip && !notifs ? Visibility.Visible : Visibility.Collapsed;
        HubNotifTile.Visibility = notifs ? Visibility.Visible : Visibility.Collapsed;
        HubEmptyTile.Visibility = Visibility.Collapsed;
        HubWideTile.Visibility = media && pip ? Visibility.Visible : Visibility.Collapsed;
        return wasWide != (HubWideTile.Visibility == Visibility.Visible);
    }

    /// <summary>PiP появился или исчез: если хаб на экране — перекладываем слоты и подгоняем высоту.</summary>
    private void OnHubPipChanged()
    {
        if (_state != IslandState.Hover || _screens.Current != IslandScreen.Main) return;
        if (ApplyHubSlots()) GoHover();
    }

    private void UpdateHubMedia()
    {
        var m = _media;
        HubCoverBrush.ImageSource = m?.Cover;
        HubWideCoverBrush.ImageSource = m?.Cover;
        ApplyMusicVisuals(m?.Cover);
        var title = string.IsNullOrEmpty(m?.Title) ? "Нет названия" : m!.Title;
        HubMediaApp.Text = m?.AppName ?? "";
        HubMediaTitle.Text = title;
        HubMediaArtist.Text = m?.Artist ?? "";
        HubMediaArtist.Visibility = string.IsNullOrEmpty(m?.Artist) ? Visibility.Collapsed : Visibility.Visible;
        HubWideTitle.Text = title;
        HubWideArtist.Text = m?.Artist ?? "";

        bool playing = m is { IsPlaying: true };
        var glyph = playing ? "" : "";
        var name = playing ? "Пауза" : "Воспроизвести";
        foreach (var b in new[] { HubPlayPauseButton, HubWidePlayPauseButton })
        {
            b.Content = glyph;
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.IsEnabled = m?.CanPlayPause ?? false;
        }
        foreach (var b in new[] { HubPrevButton, HubWidePrevButton }) b.IsEnabled = m?.CanPrevious ?? false;
        foreach (var b in new[] { HubNextButton, HubWideNextButton }) b.IsEnabled = m?.CanNext ?? false;
        if (_state == IslandState.Hover && _screens.Current == IslandScreen.Main) ApplyHubSlots();
        UpdateVolumeAttach(); // сменился источник — привязка к его аудиосессии
    }

    private void HubPlayer_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // иначе клик «пролетит» до пилюли и откроет приложение плеера уже на новом экране
        if (_media == null) return;
        _screens.Open(IslandScreen.Player);
        GoHover();
    }

    private void HubSettings_Click(object sender, RoutedEventArgs e) =>
        ((App)Application.Current).OpenSettings();

    // ---------- скриншот ----------

    private void HubScreenshot_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // клик не должен дойти до самой пилюли
        try
        {
            // Вырезка замораживает кадр: открываем её, когда пилюля досжалась, иначе хаб попадёт в снимок. Без таймеров.
            GoCompact();
            _afterResize = () => ScreenClip.Start();
        }
        catch (Exception ex) { Log.Write($"hub screenshot failed: {ex.Message}"); }
    }

    // ---------- Pomodoro ----------

    private void OnHubPomodoroChanged() => Dispatcher.BeginInvoke(new Action(() =>
    {
        if (_state == IslandState.Hover && _screens.Current == IslandScreen.Main) UpdateHubPomodoro();
    }));

    private void UpdateHubPomodoro()
    {
        var p = _pomodoro;
        if (p == null) return;
        HubPomoText.Text = p.State == PomodoroState.Idle ? "Pomodoro" : PomodoroView.FormatRemaining(p.Remaining);
        UpdateHubPomodoroRow();
    }

    private void HubPomo_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var p = _pomodoro;
            if (p == null) return;
            switch (p.State)
            {
                case PomodoroState.Idle:
                    // длина фазы могла быть сменена быстрыми кнопками (5/15 мин) — возвращаем настроенную
                    p.Configure(PomodoroLimits.ToSpan(_settings?.PomodoroWorkMinutes ?? PomodoroLimits.DefaultWorkMinutes), PomodoroLimits.ToSpan(_settings?.PomodoroBreakMinutes ?? PomodoroLimits.DefaultBreakMinutes));
                    p.Start();
                    break;
                case PomodoroState.Running: p.Pause(); break;
                default: p.Resume(); break;
            }
            UpdateHubPomodoro();
        }
        catch (Exception ex) { Log.Write($"hub pomodoro failed: {ex.Message}"); }
    }

    // ---------- быстрый запуск ----------

    private void HubCommands_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _screens.Open(IslandScreen.Commands);
            GoHover();
        }
        catch (Exception ex) { Log.Write($"commands open failed: {ex.Message}"); }
    }

    /// <summary>Список команд из commands.json; запуск — только кликом по строке (CommandLauncher.Run).</summary>
    private int BuildCommandsList()
    {
        CommandsListPanel.Children.Clear();
        var list = CommandLauncher.Load();
        int rows = 0;
        foreach (var c in list)
        {
            if (rows == CommandMaxRows) break;
            var id = c.Id;
            var row = new Border
            {
                Height = CommandRowHeight, Background = Brushes.Transparent, Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = c.Title, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0, 4, 0),
                },
            };
            System.Windows.Automation.AutomationProperties.SetName(row, "Запустить: " + c.Title);
            // Как Button.Click: команда запускается, только если нажатие началось на этой же строке и курсор с неё не уходил
            bool pressed = false;
            row.MouseLeftButtonDown += (_, e) => { pressed = true; e.Handled = true; };
            row.MouseLeave += (_, _) => pressed = false;
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (!pressed) return;
                pressed = false;
                try { CommandLauncher.Run(id); }
                catch (Exception ex) { Log.Write($"command click failed: {ex.Message}"); }
            };
            CommandsListPanel.Children.Add(row);
            rows++;
        }
        if (rows == 0)
        {
            CommandsListPanel.Children.Add(new TextBlock
            {
                Text = "Список пуст: добавьте команды в commands.json рядом с settings.json",
                FontSize = 12, Opacity = 0.6, Height = CommandRowHeight, TextWrapping = TextWrapping.Wrap,
                Padding = new Thickness(4, 6, 0, 0),
            });
            rows = 1;
        }
        return rows;
    }

    // ---------- PiP: наведение на миниатюру удерживает раскрытый хаб ----------

    private void PipHostHover(bool inside)
    {
        _hovered = inside;
        if (inside) _collapseTimer.Stop();
        else if (_state == IslandState.Hover || (_state == IslandState.Notification && _pendingFinish)) _collapseTimer.Start();
    }

    /// <summary>Прямоугольник слота A в пикселях экрана; null — хаб не на экране или ещё без раскладки.</summary>
    private PxRect? HubSlotRect()
    {
        if (_currentLayer != HubLayer || _hubPager.Page != 0 || HubSlotA.ActualWidth <= 0 || HubSlotA.ActualHeight <= 0) return null;
        var tl = HubSlotA.PointToScreen(new Point(0, 0));
        var br = HubSlotA.PointToScreen(new Point(HubSlotA.ActualWidth, HubSlotA.ActualHeight));
        return new PxRect((int)Math.Round(tl.X), (int)Math.Round(tl.Y), (int)Math.Round(br.X - tl.X), (int)Math.Round(br.Y - tl.Y));
    }
}
