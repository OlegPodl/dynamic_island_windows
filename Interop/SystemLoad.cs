using System;
using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

/// <summary>Загрузка CPU (по разнице GetSystemTimes между замерами) и занятая память в процентах.</summary>
internal sealed class SystemLoad
{
    private ulong _prevIdle, _prevKernel, _prevUser;
    private bool _hasPrev;
    private double _lastCpu;

    public (double Cpu, double Ram) Sample() => (SampleCpu(), SampleRam());

    private double SampleCpu()
    {
        if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
            return _lastCpu;

        ulong idle = ToUInt64(idleFt), kernel = ToUInt64(kernelFt), user = ToUInt64(userFt);
        if (_hasPrev)
        {
            ulong dIdle = idle - _prevIdle;
            ulong dTotal = (kernel - _prevKernel) + (user - _prevUser); // kernel включает idle
            if (dTotal > 0)
                _lastCpu = Math.Clamp(100.0 * (dTotal - dIdle) / dTotal, 0, 100);
        }
        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;
        _hasPrev = true;
        return _lastCpu;
    }

    private static double SampleRam()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref status) ? status.dwMemoryLoad : 0;
    }

    private static ulong ToUInt64(FILETIME ft) => ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
}
