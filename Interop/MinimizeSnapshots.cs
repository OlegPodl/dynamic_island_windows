using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>Снимки окон в момент сворачивания (TV-176): у свёрнутого окна DWM отдаёт пустышку, поэтому снимаем его, пока оно ещё видно.
/// Событие MINIMIZESTART, без таймера; в покое нагрузки нет. Кэш — 1 снимок на окно, ≤16, размером с рамку переключателя.</summary>
internal sealed record Snap(uint Pid, BitmapSource Img);

internal static class MinimizeSnapshots
{
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const int W = 280, H = 160;
    private static readonly SnapshotCache<Snap> Cache = new();
    private static IntPtr _hook;
    private static Native.WinEventDelegate? _proc;

    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint a);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }

    public static void Start()
    {
        if (_hook != IntPtr.Zero) return;
        _proc = OnEvent;
        _hook = Native.SetWinEventHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, _proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
    }

    public static void Stop()
    {
        if (_hook != IntPtr.Zero) Native.UnhookWinEvent(_hook);
        _hook = IntPtr.Zero; _proc = null; Cache.Clear();
    }

    public static BitmapSource? Get(long handle)
    {
        Cache.Prune(h => IsWindow((IntPtr)h));
        var e = Cache.Get(handle);
        if (e == null) return null;
        GetWindowThreadProcessId((IntPtr)handle, out var pid);
        if (pid != e.Pid) { Cache.Remove(handle); return null; } // HWND переиспользован другим процессом — снимок чужой
        return e.Img;
    }

    private static void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || hwnd == IntPtr.Zero) return;
        try
        {
            if (ev == EVENT_SYSTEM_MINIMIZEEND) { Cache.Remove((long)hwnd); return; }
            var s = Capture(hwnd);
            if (s != null) { GetWindowThreadProcessId(hwnd, out var pid); Cache.Put((long)hwnd, new Snap(pid, s)); } else Cache.Remove((long)hwnd);
        }
        catch (Exception ex) { Log.Write($"minimize snapshot failed: {ex.GetType().Name}"); }
    }

    private static BitmapSource? Capture(IntPtr hwnd)
    {
        if (IsHungAppWindow(hwnd)) return null;                                   // зависшее окно не трогаем
        if (GetWindowDisplayAffinity(hwnd, out var aff) && aff != 0) return null; // окно защищено от захвата — не снимаем
        if (!GetWindowRect(hwnd, out var r)) return null;
        int sw = r.R - r.L, sh = r.B - r.T;
        if (sw < 32 || sh < 32 || sw > 4096 || sh > 4096) return null;
        using var full = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(full))
        {
            var dc = g.GetHdc();
            try { if (!PrintWindow(hwnd, dc, 2 /*PW_RENDERFULLCONTENT*/)) return null; }
            finally { g.ReleaseHdc(dc); }
        }
        double k = Math.Min((double)W / sw, (double)H / sh);
        int tw = Math.Max(1, (int)(sw * k)), th = Math.Max(1, (int)(sh * k));
        using var small = new Bitmap(tw, th, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(full, 0, 0, tw, th);
        }
        var d = small.LockBits(new Rectangle(0, 0, tw, th), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var buf = new byte[d.Stride * th];
            Marshal.Copy(d.Scan0, buf, 0, buf.Length);
            if (SnapshotCache<Snap>.IsBlank(buf)) return null;
            var bs = BitmapSource.Create(tw, th, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, buf, d.Stride);
            bs.Freeze();
            return bs;
        }
        finally { small.UnlockBits(d); }
    }
}
