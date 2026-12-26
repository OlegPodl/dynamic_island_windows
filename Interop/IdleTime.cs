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
/// Окно спереди с уровнем целостности (IL) выше нашего — диспетчер задач, regedit, консоль администратора, UIAccess? Тогда UIPI не пускает туда нашу вставку клавиш:
/// «маска» Win не дойдёт, и Windows откроет свой «Пуск» вместе с нашим. UIPI решает по IL, а не по признаку повышения прав, поэтому сравниваем IL.
/// Один вызов на первом Win/Alt, без кэша. Нет доступа к процессу или токену — считаем, что выше.
/// </summary>
internal static class ForegroundElevation
{
    private const uint ProcessQueryLimited = 0x1000, TokenQuery = 0x0008;
    private const int TokenIntegrityLevel = 25;
    private static readonly Lazy<int> Self = new(() => IntegrityOf((uint)Environment.ProcessId));

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr p, uint flags, System.Text.StringBuilder sb, ref int size);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr token, int cls, IntPtr info, int len, out int ret);
    [DllImport("advapi32.dll")] private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
    [DllImport("advapi32.dll")] private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);

    /// <param name="lastRealPid">Последний «настоящий» передний процесс (не меню «Пуск» Windows): если спереди сейчас меню «Пуск»/поиска, права берём у него.</param>
    public static bool HigherThanUs(int lastRealPid = 0)
    {
        int pid = ForegroundPid.Get();
        if (pid == 0 || pid == Environment.ProcessId) return false;
        if (lastRealPid > 0 && lastRealPid != Environment.ProcessId && IsStartHost(pid)) pid = lastRealPid;
        return IntegrityRule.IsHigher(IntegrityOf((uint)pid), Self.Value);
    }

    /// <summary>Это процесс меню «Пуск»/поиска Windows? Один вызов на смене переднего окна.</summary>
    public static bool IsStartHost(int pid)
    {
        var p = OpenProcess(ProcessQueryLimited, false, (uint)pid);
        if (p == IntPtr.Zero) return false;
        try
        {
            var sb = new System.Text.StringBuilder(512); int size = sb.Capacity;
            return QueryFullProcessImageNameW(p, 0, sb, ref size) && DynamicIsland.Core.KeyInterceptPolicy.IsStartHostExe(sb.ToString());
        }
        finally { CloseHandle(p); }
    }

    /// <summary>RID уровня целостности процесса (0x1000 низкий, 0x2000 средний, 0x3000 высокий, 0x4000 система); int.MaxValue — не удалось узнать (считаем «выше»).</summary>
    internal static int IntegrityOf(uint pid)
    {
        var p = OpenProcess(ProcessQueryLimited, false, pid);
        if (p == IntPtr.Zero) return int.MaxValue;
        try
        {
            if (!OpenProcessToken(p, TokenQuery, out var token)) return int.MaxValue;
            try
            {
                GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out int need);
                if (need <= 0 || need > 4096) return int.MaxValue;
                var buf = Marshal.AllocHGlobal(need);
                try
                {
                    if (!GetTokenInformation(token, TokenIntegrityLevel, buf, need, out _)) return int.MaxValue;
                    var sid = Marshal.ReadIntPtr(buf); // TOKEN_MANDATORY_LABEL: первым полем идёт SID
                    int count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                    if (count <= 0) return int.MaxValue;
                    return Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(count - 1)));
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(p); }
    }
}

/// <summary>Чистое правило сравнения уровней (проверяется тестами).</summary>
internal static class IntegrityRule
{
    /// <summary>Передний процесс выше нашего по IL: UIPI не пустит нашу вставку клавиш.</summary>
    public static bool IsHigher(int foregroundIl, int selfIl) => foregroundIl > selfIl;
}
