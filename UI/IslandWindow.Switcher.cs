using System;
using System.Windows;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// Переключатель окон (TV-131): по сочетанию открывается отдельное окно со списком; в пилюле ничего не держим.
public partial class IslandWindow
{
    internal void OpenSwitcher(SwitcherService switcher)
    {
        try { SwitcherWindow.Toggle(switcher, _topOffset, Resources["IslandText"] as Brush ?? Brushes.White, SolidBackground(), Resources["IslandAccent"] as Brush ?? Brushes.White, OpenedByHook()); }
        catch (Exception ex) { Log.Write($"switcher window failed: {ex.GetType().Name}"); }
    }

    /// <summary>Alt+Tab через перехватчик: хук стоит, Alt зажат, Win — нет (у сочетания Win+Alt+A Win зажата). Тогда окно не активируем.</summary>
    private bool OpenedByHook() =>
        (Application.Current as App)?.Intercept?.Active == true && IsDown(0x12) && !IsDown(0x5B) && !IsDown(0x5C);

    private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);

    /// <summary>Фон переключателя — цвет темы пилюли, но непрозрачный: окно без прозрачности WPF, иначе DWM не рисует миниатюры (TV-143).</summary>
    private Brush SolidBackground()
    {
        var c = (_pillDefaultBackground as SolidColorBrush)?.Color ?? Color.FromRgb(0x10, 0x10, 0x10);
        var b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        b.Freeze();
        return b;
    }
}
