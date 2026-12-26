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
        try { SwitcherWindow.Toggle(switcher, _topOffset, Resources["IslandText"] as Brush ?? Brushes.White, SolidBackground(), Resources["IslandAccent"] as Brush ?? Brushes.White); }
        catch (Exception ex) { Log.Write($"switcher window failed: {ex.GetType().Name}"); }
    }

    /// <summary>Фон переключателя — цвет темы пилюли, но непрозрачный: окно без прозрачности WPF, иначе DWM не рисует миниатюры (TV-143).</summary>
    private Brush SolidBackground()
    {
        var c = (_pillDefaultBackground as SolidColorBrush)?.Color ?? Color.FromRgb(0x10, 0x10, 0x10);
        var b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        b.Freeze();
        return b;
    }
}
