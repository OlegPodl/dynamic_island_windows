using System;
using System.Runtime.InteropServices;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>
/// Пипетка (TV-68): цвет пикселя экрана. Один GetPixel по экранному DC на вызов — ни таймеров, ни хуков, ни снимков экрана.
/// Координаты — физические пиксели (процесс PerMonitorV2, GetCursorPos отдаёт их же).
/// </summary>
public static class ScreenPixel
{
    private const uint CLR_INVALID = 0xFFFFFFFF;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr hdc, int x, int y);

    /// <summary>Где курсор (физические пиксели); не вышло — null.</summary>
    public static (int X, int Y)? Cursor() => GetCursorPos(out var p) ? (p.X, p.Y) : null;

    /// <summary>Цвет пикселя экрана; вне экрана/защищённое окно/сбой — null.</summary>
    public static PickedColor? At(int x, int y)
    {
        var dc = GetDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) return null;
        try
        {
            var c = GetPixel(dc, x, y);
            return c == CLR_INVALID ? null : PickedColor.FromColorRef(c);
        }
        finally { ReleaseDC(IntPtr.Zero, dc); }
    }

    /// <summary>Цвет под курсором; null — не вышло.</summary>
    public static PickedColor? UnderCursor() => Cursor() is var (x, y) ? At(x, y) : null;
}
