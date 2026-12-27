using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// Секции вертикального хаба: уведомления в слоте плеера, последние записи буфера, быстрые кнопки Pomodoro.
// Своих таймеров нет: данные обновляются по событиям и на секундном тике часов хаба (пока хаб на экране).
public partial class IslandWindow
{
    private const int HubListRows = 3;
    private bool _hubNotifPage; // слот плеера показывает уведомления, а не музыку
    private NotificationHistory? _history;

    internal void AttachHistory(NotificationHistory history)
    {
        _history = history;
        history.Changed += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_state == IslandState.Hover && _screens.Current == IslandScreen.Main) RenderHubNotifs();
        }));
    }

    private static TextBlock HubLine(string text, double size, double opacity = 1, FontWeight? weight = null) => new()
    {
        Text = text, FontSize = size, Opacity = opacity, FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    // ---------- уведомления ----------

    private void HubNotifToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true; // клик не должен дойти до плитки плеера и открыть его
        _hubNotifPage = !_hubNotifPage;
        ApplyHubSlots();
        RenderHubNotifs();
    }

    private void HubNotifClear_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        try { _notifService?.ClearAll(); } catch (Exception ex) { Log.Write("hub notif clear failed: " + ex.GetType().Name); }
        _history?.Clear(); // Changed перерисует список; без этого записи жили бы до следующего опроса
        RenderHubNotifs();
    }

    private void OpenHubNotif(NotificationRecord r)
    {
        try
        {
            _notifService?.Open(new NotificationEntry { Id = r.Id!.Value, AppId = r.AppId!, AppName = r.AppName, Title = r.Title, Body = r.Body });
        }
        catch (Exception ex) { Log.Write("hub notif open failed: " + ex.GetType().Name); }
        RenderHubNotifs();
    }

    private void RenderHubNotifs()
    {
        var items = _history?.Snapshot() ?? Array.Empty<NotificationRecord>();
        HubNotifHeader.Text = HubSections.NotifHeader(items.Count);
        HubNotifClear.IsEnabled = HubSections.NotifClearEnabled(items.Count);
        HubNotifBack.Visibility = _media != null ? Visibility.Visible : Visibility.Collapsed;
        HubNotifList.Children.Clear();
        var now = DateTime.UtcNow;
        foreach (var r in items.Take(HubListRows))
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2), Height = NotifRowHeight, Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(HubLine(HubSections.NotifTitle(r.AppName, r.Title), 12, 1, FontWeights.SemiBold));
            if (r.Body.Length > 0) text.Children.Add(HubLine(r.Body, 11, 0.7));
            row.Children.Add(text);
            var rec = r;
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                // первый тап раскрывает, второй (по раскрытой) открывает приложение как клик по уведомлению Windows; открыть нельзя — сворачивает
                if (RowOpen(row) && rec.CanOpen) OpenHubNotif(rec);
                else ToggleNotifRow(row, text);
            };
            var age = HubLine(NotificationHistory.Age(r.AtUtc, now), 11, 0.5);
            age.Margin = new Thickness(8, 0, 0, 0);
            age.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(age, 1);
            row.Children.Add(age);
            HubNotifList.Children.Add(row);
        }
        if (items.Count == 0)
        {
            var empty = HubLine("Пока ничего не приходило", 12, 0.5);
            empty.Margin = new Thickness(0, 10, 0, 0);
            HubNotifList.Children.Add(empty);
        }
    }

    // ---------- буфер обмена ----------

    private bool ShowHubClipText => _settings?.ShowHubClipText != false;

    private void RenderHubClip()
    {
        HubClipList.Children.Clear();
        bool text = ShowHubClipText && HubFit().ClipText;
        HubClipList.Visibility = text ? Visibility.Visible : Visibility.Collapsed;
        if (!text) return; // выключено — в хабе только счётчик, текст не читается ни в одной строке
        var items = _clip?.Items ?? Array.Empty<ClipEntry>();
        foreach (var it in items.Take(HubListRows))
            HubClipList.Children.Add(HubLine(it.Preview, 12, 0.85));
        if (items.Count == 0) HubClipList.Children.Add(HubLine("Пусто", 12, 0.5));
        foreach (var child in HubClipList.Children.OfType<TextBlock>()) child.Margin = new Thickness(0, 1, 0, 1);
    }

    // ---------- Pomodoro: быстрые кнопки ----------

    private void HubPomoChip_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        try
        {
            var p = _pomodoro;
            if (p == null || sender is not Button { Tag: string tag }) return;
            switch (tag)
            {
                case "pause": if (p.State == PomodoroState.Running) p.Pause(); else p.Resume(); break;
                case "stop":
                    if (!_stopHold.ClickShouldCommit()) return; // клик мышью без удержания не останавливает
                    p.Cancel();
                    break;
                default:
                    int work = tag == "focus" ? _settings?.PomodoroWorkMinutes ?? PomodoroLimits.DefaultWorkMinutes : int.Parse(tag);
                    p.Configure(PomodoroLimits.ToSpan(work), PomodoroLimits.ToSpan(_settings?.PomodoroBreakMinutes ?? PomodoroLimits.DefaultBreakMinutes));
                    p.Start();
                    break;
            }
            UpdateHubPomodoro();
        }
        catch (Exception ex) { Log.Write($"hub pomodoro chip failed: {ex.GetType().Name}"); }
    }

    private void UpdateHubPomodoroRow()
    {
        var p = _pomodoro;
        if (p == null || !HubFit().Pomodoro) { HubPomoRow.Visibility = Visibility.Collapsed; return; }
        HubPomoRow.Visibility = Visibility.Visible;
        var v = HubSections.PomodoroRow(p.State, p.Phase, p.Remaining);
        HubPomoRowText.Text = v.Text;
        var idle = p.State == PomodoroState.Idle;
        if (_pomoRowIdle != idle) { _pomoRowIdle = idle; AnimatePomoRowSwap(idle); } // анимация только при смене состояния, не на тике
        foreach (var b in new[] { HubPomoChip1, HubPomoChip2, HubPomoChip3 }) b.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        HubPomoChipPause.Visibility = HubPomoChipStop.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        HubPomoChipPause.Content = v.PauseLabel;
    }
}
