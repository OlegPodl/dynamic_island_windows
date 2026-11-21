using System;
using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

/// <summary>Дешёвые системные счётчики для монитора (TV-54): память в байтах, число процессов и потоков.</summary>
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
