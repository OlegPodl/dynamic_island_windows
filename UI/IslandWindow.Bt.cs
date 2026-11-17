using System;
using System.Windows;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// TV-42ui: заряд Bluetooth-устройств строкой под датой на главном экране. Без таймеров: обновляем по событию сервиса
// и вместе с часами (они и так тикают, пока пилюля раскрыта).
public partial class IslandWindow
{
    private BtBatteryService? _bt;

    internal void AttachBt(BtBatteryService bt)
    {
        _bt = bt;
        bt.Changed += OnBtChanged;
    }

    private void OnBtChanged()
    {
        try { UpdateBt(); }
        catch (Exception ex) { Log.Write($"bt line failed: {ex.GetType().Name}"); }
    }

    private void UpdateBt()
    {
        var text = _bt == null ? null : BtView.Format(_bt.Devices);
        if (text == null) { BtText.Visibility = Visibility.Collapsed; return; }
        if (BtText.Text != text) BtText.Text = text;
        BtText.Visibility = Visibility.Visible;
    }
}
