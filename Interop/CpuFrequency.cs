using System;
using System.Runtime.InteropServices;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>
/// Текущая частота CPU = базовая (MaxMhz из CallNtPowerInformation, читается один раз) × «Processor Information\% Processor Performance\_Total» / 100
/// (то же, что показывает диспетчер задач; CurrentMhz из CallNtPowerInformation застревает на базовой). Один PDH-счётчик на всё время
/// между Open() и Close(); в тике — только PdhCollectQueryData + чтение. Без WMI и без System.Diagnostics.PerformanceCounter.
/// Не потокобезопасен (зовётся под замком монитора).
/// </summary>
internal sealed class CpuFrequency : IDisposable
{
    private const uint PdhFmtDouble = 0x200;
    private IntPtr _query, _counter;
    private int _baseMhz;
    private bool _primed;

    public bool Open()
    {
        if (_query != IntPtr.Zero) return true;
        _baseMhz = SystemStats.BaseMhz();
        if (_baseMhz <= 0) return false;
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0) { _query = IntPtr.Zero; return false; }
            if (PdhAddEnglishCounterW(_query, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out _counter) != 0)
            { Close(); return false; }
            PdhCollectQueryData(_query); // опорная точка
            _primed = false;
            return true;
        }
        catch { Close(); return false; }
    }

    /// <summary>МГц; 0 — счётчика нет или данных ещё нет.</summary>
    public int Sample()
    {
        if (_query == IntPtr.Zero) return 0;
        try
        {
            if (PdhCollectQueryData(_query) != 0) return 0;
            if (PdhGetFormattedCounterValue(_counter, PdhFmtDouble, out _, out var v) != 0 || v.Status != 0) return 0;
            _primed = true;
            return SystemMonitorMath.CpuMhz(_baseMhz, v.Value);
        }
        catch { return 0; }
    }

    public void Close()
    {
        if (_query != IntPtr.Zero) { try { PdhCloseQuery(_query); } catch { } }
        _query = _counter = IntPtr.Zero;
        _primed = false;
    }

    public void Dispose() => Close();

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE { public uint Status; public double Value; }

    [DllImport("pdh.dll")] private static extern uint PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PDH_FMT_COUNTERVALUE value);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
}
