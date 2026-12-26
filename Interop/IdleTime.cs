using System;
using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

/// <summary>Сколько времени прошло с последнего ввода (клавиатура/мышь). Один вызов по требованию, без опроса.</summary>
internal static class IdleTime
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO p);

    public static TimeSpan Get()
    {
        var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref li)) return TimeSpan.Zero;
        // тики 32-битные и переполняются раз в 49 суток: разность в uint это учитывает
        uint ms = unchecked((uint)Environment.TickCount - li.dwTime);
        return TimeSpan.FromMilliseconds(ms);
    }
}

/// <summary>Процесс переднего окна (0 — нет).</summary>
internal static class ForegroundPid
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    public static int Get()
    {
        var h = GetForegroundWindow();
        return h != IntPtr.Zero && GetWindowThreadProcessId(h, out uint p) != 0 ? (int)p : 0;
    }
}
