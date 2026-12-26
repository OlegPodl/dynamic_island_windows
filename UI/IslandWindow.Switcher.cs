using System;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// Переключатель окон (TV-131): по сочетанию открывается отдельное окно со списком; в пилюле ничего не держим.
public partial class IslandWindow
{
    internal void OpenSwitcher(SwitcherService switcher)
    {
        try { SwitcherWindow.Toggle(switcher, _topOffset, Resources["IslandText"] as Brush ?? Brushes.White); }
        catch (Exception ex) { Log.Write($"switcher window failed: {ex.GetType().Name}"); }
    }
}
