using System;
using System.Windows;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// TV-30ui: живая миниатюра PiP браузера под пилюлей. Хост создаётся только пока PiP есть; таймеров опроса нет —
// всё по событиям PipWatcher (WinEvent), перерисовку миниатюры делает DWM.
public partial class IslandWindow
{
    private PipWatcher? _pip;
    private PipHostWindow? _pipHost;
    private IntPtr _pipHostSource;
    private Brush? _pipBrushFor, _pipBrush;

    internal void AttachPip(PipWatcher pip)
    {
        _pip = pip;
        pip.Changed += OnPipChanged;
        pip.Start();
    }

    private void OnPipChanged()
    {
        // WinEvent приходит на UI-поток, но событие закрытия PiP может обогнать нас — любая ошибка не роняет пилюлю
        try { UpdatePip(); }
        catch (Exception ex) { Log.Write($"pip update failed: {ex.Message}"); }
    }

    private void UpdatePip()
    {
        var src = _pip?.Source ?? IntPtr.Zero;
        bool want = src != IntPtr.Zero && !Dormant;
        if (!want)
        {
            ClosePipHost();
            return;
        }

        if (_pipHost == null || _pipHost.IsClosing)
        {
            _pipHost = new PipHostWindow(() => _pip?.Activate());
            _pipHostSource = IntPtr.Zero;
        }
        if (_pipHostSource != src)
        {
            if (!_pipHost.Attach(src)) { ClosePipHost(); return; }
            _pipHostSource = src;
            if (!RelayoutPip()) { ClosePipHost(); return; }
            _pipHost.Appear();
            return;
        }
        if (!RelayoutPip()) ClosePipHost();
    }

    private void ClosePipHost()
    {
        var host = _pipHost;
        _pipHost = null;
        _pipHostSource = IntPtr.Zero;
        host?.Disappear();
    }

    /// <summary>Размер и положение хоста по текущей пилюле (ширина, низ, цвет). false — показывать нечего.</summary>
    private bool RelayoutPip()
    {
        if (_pipHost == null || _pip == null) return true;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var (sw, sh) = _pip.SourceSize;
            var layout = PipLayout.Compute(sw, sh,
                (int)Math.Round(Pill.ActualWidth * dpi),
                (int)Math.Round((_topOffset + Pill.ActualHeight) * dpi),
                (int)Math.Round(SystemParameters.PrimaryScreenWidth * dpi), dpi);
            if (layout is not { } l) return false;
            _pipHost.Layout(l.Host, l.Thumb, OpaqueLike(Pill.Background));
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"pip layout failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>Рамка хоста в цвет пилюли (в т.ч. цвет от обложки), но без альфы: окно WPF без прозрачности её не понимает.</summary>
    private Brush OpaqueLike(Brush pill)
    {
        if (ReferenceEquals(pill, _pipBrushFor) && _pipBrush != null) return _pipBrush;
        var c = pill is SolidColorBrush s ? s.Color : Colors.Black;
        var b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        b.Freeze();
        _pipBrushFor = pill;
        _pipBrush = b;
        return b;
    }

    private void DisposePip()
    {
        if (_pip != null) { _pip.Changed -= OnPipChanged; _pip.Dispose(); }
        ClosePipHost();
    }
}
