using System;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// «Пуск»-поиск (TV-130): по сочетанию открывается отдельное окно ввода; в пилюле ничего не держим.
public partial class IslandWindow
{
    internal void OpenStart(StartService start)
    {
        try { StartWindow.Toggle(start, _topOffset, Resources["IslandText"] as Brush ?? Brushes.White); }
        catch (Exception ex) { Log.Write($"start window failed: {ex.GetType().Name}"); }
    }
}
