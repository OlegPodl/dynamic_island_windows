using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// Плитки Wi-Fi и Bluetooth в хабе (TV-138). Состояние читаем при показе хаба и по событию радио — без опроса и таймеров.
// События Windows.Devices.Radios приходят не на UI-потоке: в окно — только через Dispatcher.
public partial class IslandWindow
{
    private RadioToggles? _radioState;
    private RadioService? _radioService;
    private bool _radioRefreshing;
    private readonly bool[] _radioBusy = new bool[2];

    internal void AttachRadios(RadioToggles state, RadioService service)
    {
        _radioState = state;
        _radioService = service;
        state.Changed += (_, _) => Dispatcher.BeginInvoke(new Action(OnRadioChanged)); // поток WinRT -> UI
    }

    private void OnRadioChanged()
    {
        try { UpdateRadioTiles(); }
        catch (Exception ex) { Log.Write($"radio tiles failed: {ex.GetType().Name}"); }
    }

    /// <summary>Перечитать радио: на показе хаба. Один запрос за раз.</summary>
    private void RefreshRadios()
    {
        UpdateRadioTiles();
        if (_radioService == null || _radioRefreshing) return;
        _radioRefreshing = true;
        _ = RefreshRadiosAsync(_radioService);
    }

    private async Task RefreshRadiosAsync(RadioService service)
    {
        try { await service.RefreshAsync(); }
        catch (Exception ex) { Log.Write($"radio refresh failed: {ex.GetType().Name}"); }
        finally { _ = Dispatcher.BeginInvoke(new Action(() => { _radioRefreshing = false; OnRadioChanged(); })); }
    }

    private void UpdateRadioTiles()
    {
        if (_radioState == null) return;
        bool a = UpdateRadioTile(RadioKind.WiFi, HubWifiTile, WifiGlyph, WifiText);
        bool b = UpdateRadioTile(RadioKind.Bluetooth, HubBtRadioTile, BtRadioGlyph, BtRadioText);
        if (a || b) ReflowMainTiles(); // скрытая плитка не занимает ячейку на главной
    }

    /// <summary>true — видимость плитки изменилась.</summary>
    private bool UpdateRadioTile(RadioKind kind, FrameworkElement tile, FrameworkElement glyph, System.Windows.Controls.TextBlock text)
    {
        var s = _radioState!.Get(kind);
        var vis = RadioView.Visible(s) ? Visibility.Visible : Visibility.Collapsed;
        bool changed = tile.Visibility != vis;
        tile.Visibility = vis;
        var label = RadioView.Label(kind, s);
        if (text.Text != label) text.Text = label;
        var hint = RadioView.Hint(kind, s);
        if (!Equals(tile.ToolTip, hint)) tile.ToolTip = hint;
        System.Windows.Automation.AutomationProperties.SetName(tile, hint);
        glyph.Opacity = !s.Available ? 0.3 : s.On ? 1 : 0.55;
        if (glyph is System.Windows.Controls.TextBlock g)
            g.Foreground = s.On && s.Available ? (Resources["IslandAccent"] as Brush ?? Brushes.White) : (Resources["IslandText"] as Brush ?? Brushes.White);
        tile.Cursor = s.Available ? Cursors.Hand : Cursors.Arrow;
        return changed;
    }

    private void HubWifi_Click(object sender, MouseButtonEventArgs e) { e.Handled = true; ToggleRadio(RadioKind.WiFi); }
    private void HubBtRadio_Click(object sender, MouseButtonEventArgs e) { e.Handled = true; ToggleRadio(RadioKind.Bluetooth); }

    /// <summary>Явное действие пользователя; повторное нажатие, пока прошлое идёт, игнорируем.</summary>
    private void ToggleRadio(RadioKind kind)
    {
        if (_radioState == null || _radioService == null || _hubEdit) return;
        var target = _radioState.TargetOn(kind);
        int i = (int)kind;
        if (target == null || _radioBusy[i]) return;
        _radioBusy[i] = true;
        _ = ToggleRadioAsync(_radioService, kind, target.Value, i);
    }

    private async Task ToggleRadioAsync(RadioService service, RadioKind kind, bool on, int i)
    {
        try { await service.SetAsync(kind, on); }
        catch (Exception ex) { Log.Write($"radio toggle failed: {ex.GetType().Name}"); }
        finally { _ = Dispatcher.BeginInvoke(new Action(() => { _radioBusy[i] = false; RefreshRadios(); })); }
    }
}
