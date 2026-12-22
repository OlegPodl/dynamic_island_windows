using System;
using System.Runtime.InteropServices;
using System.Text;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>Один замер «занят ли пользователь полноэкранным»: код системы и что за окно спереди — для решения и для журнала.</summary>
internal readonly record struct FullscreenProbe(int State, bool Hide, string? Class, ScreenRect Foreground, ScreenRect Monitor, int Pid = 0);

/// <summary>
/// Занят ли пользователь полноэкранным приложением (игра, видео, презентация) на мониторе пилюли.
/// Вопрос задаётся таймером раз в 2 с, пока включено «прятать в полноэкранном».
/// </summary>
internal static class FullscreenState
{
    internal const int QUNS_BUSY = FullscreenRules.Busy;
    internal const int QUNS_RUNNING_D3D_FULL_SCREEN = FullscreenRules.D3DFullScreen;
    internal const int QUNS_PRESENTATION_MODE = FullscreenRules.Presentation;

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);

    /// <summary>Имя игры по pid: заголовок переднего окна, иначе описание файла, иначе имя exe. Зовётся один раз на старте сессии.</summary>
    internal static string? GameName(int pid)
    {
        try
        {
            var fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && GetWindowThreadProcessId(fg, out uint p) != 0 && p == (uint)pid)
            {
                var sb = new StringBuilder(256);
                if (GetWindowText(fg, sb, sb.Capacity) > 0 && !string.IsNullOrWhiteSpace(sb.ToString())) return sb.ToString();
            }
            var exe = ImagePath(pid);
            if (exe != null)
                return NameFromImage(exe, p => System.Diagnostics.FileVersionInfo.GetVersionInfo(p).FileDescription, DriveTypeOf);
            using var proc = System.Diagnostics.Process.GetProcessById(pid);
            return proc.ProcessName;
        }
        catch { return null; }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder sb, ref int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    /// <summary>
    /// Имя по пути exe: описание файла, иначе имя файла. Сетевой путь (UNC, сетевой диск) не открываем: чтение версии по SMB
    /// на UI-потоке зависает или шлёт NTLM-хэш на чужой сервер (TV-113) — берём имя файла из самого пути.
    /// </summary>
    internal static string NameFromImage(string exe, Func<string, string?> description, Func<string, System.IO.DriveType> driveType)
    {
        if (!FileShelf.IsNetworkPath(exe, driveType))
        {
            string? d = null;
            try { d = description(exe); } catch { }
            if (!string.IsNullOrWhiteSpace(d)) return d;
        }
        return System.IO.Path.GetFileNameWithoutExtension(exe);
    }

    private static System.IO.DriveType DriveTypeOf(string root) => new System.IO.DriveInfo(root).DriveType;

    /// <summary>
    /// Путь exe процесса от ядра (QueryFullProcessImageName), а не Process.MainModule: тот читает путь из PEB процесса,
    /// а его процесс может подделать (например, на UNC-путь). null — не удалось узнать.
    /// </summary>
    internal static string? ImagePath(int pid)
    {
        if (pid <= 0) return null;
        IntPtr h = IntPtr.Zero;
        try
        {
            h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
            if (h == IntPtr.Zero) return null;
            var sb = new StringBuilder(1024);
            int n = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null;
        }
        catch { return null; }
        finally { if (h != IntPtr.Zero) CloseHandle(h); }
    }

    /// <summary>Браузер ли процесс pid (по имени exe). Не получилось узнать — не браузер (прячем, как раньше).</summary>
    internal static bool IsBrowserPid(int pid)
    {
        return BrowserList.IsBrowser(ImagePath(pid));
    }

    /// <summary>Какие состояния считаем «не беспокоить». Чистая функция — покрыта тестом.</summary>
    internal static bool IsBusyState(int state) => FullscreenRules.IsBusyState(state);

    /// <summary>Замер для пилюли pill. При любой ошибке — «не прятать» (лучше показать лишнее, чем потерять пилюлю).</summary>
    public static FullscreenProbe Probe(IntPtr pill, bool showOverBrowser = false)
    {
        try
        {
            if (SHQueryUserNotificationState(out int s) != 0) return default;
            if (!IsBusyState(s)) return new FullscreenProbe(s, false, null, default, default);
            var fg = GetForegroundWindow();
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            const uint MONITOR_DEFAULTTONEAREST = 2;
            if (!GetMonitorInfo(MonitorFromWindow(pill, MONITOR_DEFAULTTONEAREST), ref mi)) return new FullscreenProbe(s, false, null, default, default);
            var mon = new ScreenRect(mi.rcMonitor.L, mi.rcMonitor.T, mi.rcMonitor.R, mi.rcMonitor.B);
            ScreenRect win = default;
            string? cls = null;
            bool own = false;
            int fpid = 0;
            if (fg != IntPtr.Zero && GetWindowRect(fg, out var r))
            {
                win = new ScreenRect(r.L, r.T, r.R, r.B);
                var sb = new StringBuilder(256);
                cls = GetClassName(fg, sb, sb.Capacity) > 0 ? sb.ToString() : null;
                GetWindowThreadProcessId(fg, out uint pid);
                own = pid == (uint)Environment.ProcessId;
                fpid = (int)pid;
            }
            bool hide = FullscreenRules.ShouldHide(s, win, mon, cls, own);
            // имя exe спрашиваем, только если опция включена и замер уже решил «прятать»: в обычном состоянии это ничего не стоит
            if (hide && showOverBrowser && s != FullscreenRules.Presentation && IsBrowserPid(fpid)) hide = false;
            return new FullscreenProbe(s, hide, cls, win, mon, fpid);
        }
        catch { return default; }
    }
}
