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

/// <summary>
/// Окно спереди запущено с правами выше наших (диспетчер задач, regedit, консоль администратора)? Тогда UIPI не пускает туда нашу вставку клавиш:
/// «маска» Win не дойдёт, и Windows откроет свой «Пуск» вместе с нашим. Один вызов на первом Win/Alt, без кэша. Нет доступа к процессу — считаем, что выше.
/// </summary>
internal static class ForegroundElevation
{
    private const uint ProcessQueryLimited = 0x1000, TokenQuery = 0x0008;
    private const int TokenElevation = 20;
    private static readonly Lazy<bool> Self = new(() => IsElevated((uint)Environment.ProcessId));

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int ret);

    public static bool HigherThanUs()
    {
        int pid = ForegroundPid.Get();
        if (pid == 0 || pid == Environment.ProcessId) return false;
        return IsElevated((uint)pid) && !Self.Value;
    }

    private static bool IsElevated(uint pid)
    {
        var p = OpenProcess(ProcessQueryLimited, false, pid);
        if (p == IntPtr.Zero) return true; // нет доступа — как правило процесс выше наших прав
        try
        {
            if (!OpenProcessToken(p, TokenQuery, out var token)) return true;
            try { return GetTokenInformation(token, TokenElevation, out int e, sizeof(int), out _) && e != 0; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(p); }
    }
}
