using System;
using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

/// <summary>
/// Раскладка окна, где сейчас ввод (TV-65): поток окна с фокусом клавиатуры (GetGUIThreadInfo), а не окна верхнего уровня —
/// в новом Блокноте и других составных окнах ввод живёт в другом потоке. Три системных вызова, без хуков клавиатуры.
/// </summary>
internal static class FocusLayout
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int L, T, R, B; }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize, flags;
        public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr pid);
    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] private static extern uint GetWindowThread(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int n);

    /// <summary>HKL окна ввода и класс окна переднего плана (TV-78: окнам оболочки не верим); HKL 0 — окна в фокусе нет.</summary>
    public static DynamicIsland.Core.LayoutSample Current()
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return default;
        uint thread = GetWindowThread(fg, out uint pid);
        IntPtr focus = IntPtr.Zero;
        var gti = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (GetGUIThreadInfo(thread, ref gti) && gti.hwndFocus != IntPtr.Zero)
        {
            uint focusThread = GetWindowThreadProcessId(gti.hwndFocus, IntPtr.Zero);
            if (focusThread != 0) { thread = focusThread; focus = gti.hwndFocus; }
        }
        return new DynamicIsland.Core.LayoutSample(GetKeyboardLayout(thread).ToInt64(), ClassOf(fg), pid, focus, fg, InputMode.Get(fg, focus));
    }

    private static readonly InputModeCache InputMode = new(PerWindowInput);

    private const uint SPI_GETTHREADLOCALINPUTSETTINGS = 0x104E;
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool GetSystemFlag(uint action, uint param, out int value, uint winIni);

    /// <summary>
    /// TV-82: «своя раскладка у каждого окна» (параметры ввода Windows). false — один язык на все приложения (по умолчанию);
    /// так же считаем, если спросить не удалось.
    /// </summary>
    internal static bool PerWindowInput() => GetSystemFlag(SPI_GETTHREADLOCALINPUTSETTINGS, 0, out int on, 0) && on != 0;

    /// <summary>TV-82: для строки журнала — имя процесса окна и класс окна с фокусом.</summary>
    public static DynamicIsland.Core.LayoutOrigin Origin(DynamicIsland.Core.LayoutSample s) =>
        new(SameOwner(s) ? ProcessName(s.ProcessId) : null, s.FocusWindow == IntPtr.Zero ? null : ClassOf(s.FocusWindow));

    /// <summary>Пока шли к журналу, окно могло закрыться, а pid — достаться чужому процессу: тогда имени не пишем.</summary>
    private static bool SameOwner(DynamicIsland.Core.LayoutSample s)
    {
        if (s.Window == IntPtr.Zero) return true; // замер без окна — сверять не с чем
        GetWindowThread(s.Window, out uint now);
        return now == s.ProcessId;
    }

    private static string? ProcessName(uint pid)
    {
        if (pid == 0) return null;
        try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); return p.ProcessName; }
        catch (ArgumentException) { return null; }          // процесс уже завершился
        catch (InvalidOperationException) { return null; }
    }

    private static string? ClassOf(IntPtr h)
    {
        var cls = new System.Text.StringBuilder(128);
        return GetClassName(h, cls, cls.Capacity) > 0 ? cls.ToString() : null;
    }
}
