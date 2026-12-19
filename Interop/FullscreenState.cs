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
            using var proc = System.Diagnostics.Process.GetProcessById(pid);
            string? exe = null;
            try { exe = proc.MainModule?.FileName; } catch { }
            if (exe != null)
            {
                var d = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileDescription;
                if (!string.IsNullOrWhiteSpace(d)) return d;
                return System.IO.Path.GetFileNameWithoutExtension(exe);
            }
            return proc.ProcessName;
        }
        catch { return null; }
    }

    /// <summary>Жив ли процесс игры (зовётся на тике, пока игра не в фокусе). При ошибке — жив: лучше не закрыть сессию лишний раз.</summary>
    internal static bool IsAlive(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; } // процесса с таким pid нет
        catch { return true; }
    }

    /// <summary>Какие состояния считаем «не беспокоить». Чистая функция — покрыта тестом.</summary>
    internal static bool IsBusyState(int state) => FullscreenRules.IsBusyState(state);

    /// <summary>Замер для пилюли pill. При любой ошибке — «не прятать» (лучше показать лишнее, чем потерять пилюлю).</summary>
    public static FullscreenProbe Probe(IntPtr pill)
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
            return new FullscreenProbe(s, FullscreenRules.ShouldHide(s, win, mon, cls, own), cls, win, mon, fpid);
        }
        catch { return default; }
    }
}
