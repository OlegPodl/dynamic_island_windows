using System;
using System.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// HUD смены раскладки (TV-65, вариант В по решению владельца): документированного события смены раскладки без хука клавиатуры
/// нет, поэтому сверяем раскладку окна ввода раз в 250 мс (3 системных вызова) и сразу при смене окна (EVENT_SYSTEM_FOREGROUND).
/// Таймер и хук живут только пока HUD включён. Start/SetEnabled/Dispose — в UI-потоке (WinEvent-хуку нужен его цикл сообщений).
/// </summary>
public sealed class KeyboardLayoutService : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, WINEVENT_OUTOFCONTEXT = 0x0000, WINEVENT_SKIPOWNPROCESS = 0x0002;

    private readonly Action<Action> _post;
    private readonly Func<LayoutSample> _sample;
    private readonly Func<long> _clockMs;
    private readonly bool _useOsHooks;
    private readonly object _gate = new();
    private readonly LayoutTracker _tracker = new();
    private Native.WinEventDelegate? _proc; // держим делегат, пока висит хук
    private IntPtr _hook;
    private Timer? _timer;
    private bool _on, _disposed;

    /// <summary>Язык ввода сменился. Через post (в UI-потоке).</summary>
    public event Action<LayoutChange>? Changed;

    public KeyboardLayoutService(Action<Action> post) : this(post, FocusLayout.Current, true, () => Environment.TickCount64) { }

    /// <summary>Для тестов: замер без окна (окно считается тем же).</summary>
    internal KeyboardLayoutService(Action<Action> post, Func<long> sample, bool osHooks)
        : this(post, () => new LayoutSample(sample(), 0), osHooks, () => Environment.TickCount64) { }

    internal KeyboardLayoutService(Action<Action> post, Func<LayoutSample> sample, bool osHooks, Func<long> clockMs)
    {
        _post = post; _sample = sample; _useOsHooks = osHooks; _clockMs = clockMs;
    }

    /// <summary>Включить/выключить из настроек (KeyboardLayoutHudEnabled). Включение HUD не показывает — только отсчёт.</summary>
    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_disposed || enabled == _on) return;
            _on = enabled;
            _tracker.Reset();
            if (!enabled)
            {
                _timer?.Dispose(); _timer = null;
                Unhook();
                return;
            }
        }
        Sample(); // отсчёт
        if (!_useOsHooks) return;
        _proc = OnForeground;
        _hook = Native.SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (_hook == IntPtr.Zero) Log.Write("layout: foreground hook failed");
        lock (_gate)
            if (_on && !_disposed) _timer = new Timer(_ => Sample(), null, KeyboardLayouts.PollInterval, KeyboardLayouts.PollInterval);
    }

    private void OnForeground(IntPtr h, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time) => Sample();

    /// <summary>Один замер: раскладка окна ввода → при смене языка в том же окне событие (TV-78: Alt+Tab — не смена).</summary>
    internal void Sample()
    {
        try
        {
            lock (_gate) if (!_on || _disposed) return; // запоздавший тик после выключения ОС не трогает
            var sample = _sample();
            long now = _clockMs();
            LayoutChange change;
            lock (_gate)
            {
                if (!_on || _disposed || !_tracker.OnSample(sample, now, out change)) return;
            }
            _post(() =>
            {
                try { if (!_disposed) Changed?.Invoke(change); }
                catch (Exception ex) { Log.Write($"layout changed failed: {ex.Message}"); }
            });
        }
        catch (Exception ex) { Log.Write($"layout sample failed: {ex.Message}"); }
    }

    private void Unhook()
    {
        if (_hook != IntPtr.Zero) { Native.UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
        _proc = null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _on = false;
            _timer?.Dispose(); _timer = null;
        }
        Unhook();
    }
}
