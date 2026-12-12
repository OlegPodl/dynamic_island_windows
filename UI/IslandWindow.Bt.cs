using System;
using System.Windows;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// заряд Bluetooth-устройств строкой под датой на главном экране. Без таймеров: обновляем по событию сервиса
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
        bool was = HubBtTile.Visibility == Visibility.Visible;
        UpdateBtTile();
        if (was != (HubBtTile.Visibility == Visibility.Visible)) ReflowMainTiles(); // скрытая плитка не занимает ячейку на главной
    }

    private void UpdateBtTile()
    {
        var text = _bt == null ? null : BtView.Lowest(_bt.Devices);
        if (text == null) { HubBtTile.Visibility = Visibility.Collapsed; return; }
        if (BtText.Text != text) BtText.Text = text;
        var full = BtView.Format(_bt!.Devices);
        if (!Equals(HubBtTile.ToolTip, full)) HubBtTile.ToolTip = full;
        HubBtTile.Visibility = Visibility.Visible;
    }
}
