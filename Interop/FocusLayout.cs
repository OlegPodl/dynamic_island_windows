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
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);

    /// <summary>HKL окна ввода и окно переднего плана (TV-78: смена окна — не смена раскладки); HKL 0 — окна в фокусе нет.</summary>
    public static DynamicIsland.Core.LayoutSample Current()
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return default;
        uint thread = GetWindowThreadProcessId(fg, IntPtr.Zero);
        var gti = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (GetGUIThreadInfo(thread, ref gti) && gti.hwndFocus != IntPtr.Zero)
        {
            uint focusThread = GetWindowThreadProcessId(gti.hwndFocus, IntPtr.Zero);
            if (focusThread != 0) thread = focusThread;
        }
        return new DynamicIsland.Core.LayoutSample(GetKeyboardLayout(thread).ToInt64(), fg.ToInt64());
    }
}
