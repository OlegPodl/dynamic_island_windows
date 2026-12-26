using System;
using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

/// <summary>Дешёвые системные счётчики для монитора: память в байтах, число процессов и потоков.</summary>
internal static class SystemStats
{
    public static (long Used, long Total) Ram()
    {
        var s = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref s)) return (0, 0);
        return ((long)(s.ullTotalPhys - s.ullAvailPhys), (long)s.ullTotalPhys);
    }

    public static (int Processes, int Threads) Counts()
    {
        var p = new PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>() };
        return GetPerformanceInfo(ref p, p.cb) ? ((int)p.ProcessCount, (int)p.ThreadCount) : (0, 0);
    }

    /// <summary>Базовая (номинальная) частота процессора, МГц: максимум MaxMhz по ядрам; 0, если система не ответила. Читается один раз при старте монитора.</summary>
    public static int BaseMhz()
    {
        int n = Environment.ProcessorCount;
        int size = Marshal.SizeOf<PROCESSOR_POWER_INFORMATION>();
        IntPtr buf = Marshal.AllocHGlobal(size * n);
        try
        {
            if (CallNtPowerInformation(11, IntPtr.Zero, 0, buf, (uint)(size * n)) != 0) return 0;
            uint max = 0;
            for (int i = 0; i < n; i++) max = Math.Max(max, Marshal.PtrToStructure<PROCESSOR_POWER_INFORMATION>(buf + i * size).MaxMhz);
            return (int)max;
        }
        catch { return 0; }
        finally { Marshal.FreeHGlobal(buf); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESSOR_POWER_INFORMATION
    {
        public uint Number, MaxMhz, CurrentMhz, MhzLimit, MaxIdleState, CurrentIdleState;
    }

    [DllImport("powrprof.dll")] private static extern int CallNtPowerInformation(int level, IntPtr input, uint inLen, IntPtr output, uint outLen);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PERFORMANCE_INFORMATION
    {
        public uint cb;
        public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
        public uint HandleCount, ProcessCount, ThreadCount;
    }

    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX s);
    [DllImport("psapi.dll")] private static extern bool GetPerformanceInfo(ref PERFORMANCE_INFORMATION p, uint size);
}
