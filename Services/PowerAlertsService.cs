using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// Уведомления о питании (TV-40): зарядка подключена/отключена, 20% и 10%. Bluetooth-наушники — BtBatteryService (TV-42).
/// Только события Windows: WM_POWERBROADCAST (процент заряда и источник питания) ; ни таймера, ни опроса. На ПК без батареи питание не слушаем. Создавать и Dispose в UI-потоке.
/// </summary>
public sealed class PowerAlertsService : IDisposable
{
    private readonly IslandQueue _queue;
    private readonly Func<bool> _isEnabled;
    private readonly Dispatcher _dispatcher;
    private readonly PowerAlertTracker _tracker = new();
    private HwndSource? _source;
    private IntPtr _pctNotify, _acNotify;
    private volatile bool _disposed;

    public PowerAlertsService(IslandQueue queue, Func<bool> isEnabled, Dispatcher dispatcher)
    {
        _queue = queue; _isEnabled = isEnabled; _dispatcher = dispatcher;
    }

    public void Start(IntPtr hwnd)
    {
        if (ReadPowerStatus(out int pct, out bool onAc))
        {
            _tracker.Baseline(pct, onAc);
            _source = HwndSource.FromHwnd(hwnd);
            _source?.AddHook(WndProc);
            _pctNotify = PowerSettings.Register(hwnd, PowerSettings.BatteryPercent);
            _acNotify = PowerSettings.Register(hwnd, PowerSettings.AcDcSource);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!PowerSettings.TryParse(msg, wParam, lParam, out var guid, out var value)) return IntPtr.Zero;
        var (pct, onAc) = PowerSettings.Interpret(guid, value);
        if (pct == null && onAc == null) return IntPtr.Zero;
        try
        {
            foreach (var a in _tracker.Update(pct, onAc))
            {
                if (!_isEnabled()) continue;
                var (title, body, glyph, priority) = PowerAlertTracker.Text(a);
                _queue.Enqueue(new IslandItem { AppName = "Питание", Title = title, Body = body, Glyph = glyph, Priority = priority });
            }
        }
        catch (Exception ex) { Log.Write($"power alert failed: {ex.Message}"); }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

    /// <summary>false — батареи нет (настольный ПК) или данных нет: питание не слушаем.</summary>
    private static bool ReadPowerStatus(out int percent, out bool onAc)
    {
        percent = 100; onAc = true;
        if (!GetSystemPowerStatus(out var s) || (s.BatteryFlag & 128) != 0 || s.BatteryLifePercent > 100) return false;
        percent = s.BatteryLifePercent; onAc = s.ACLineStatus != 0;
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _source?.RemoveHook(WndProc);
        PowerSettings.Unregister(_pctNotify);
        PowerSettings.Unregister(_acNotify);
    }
}
