using System;
using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

/// <summary>
/// DWM-миниатюра окна: живая копия чужого окна внутри нашего. Только чтение, без инъекций.
/// Рисует сам DWM — своего кадрового цикла и таймеров нет.
/// </summary>
internal sealed class PipThumbnail : IDisposable
{
    private IntPtr _thumb;

    public bool IsLive => _thumb != IntPtr.Zero;

    /// <summary>Связывает источник с окном-хозяином. false — не вышло (окно закрылось, DWM выключен).</summary>
    public bool Register(IntPtr host, IntPtr source)
    {
        Unregister();
        try { return DwmRegisterThumbnail(host, source, out _thumb) == 0 && _thumb != IntPtr.Zero; }
        catch { _thumb = IntPtr.Zero; return false; }
    }

    /// <summary>Родной размер источника (для соотношения сторон).</summary>
    public bool TryGetSourceSize(out int w, out int h)
    {
        w = h = 0;
        if (_thumb == IntPtr.Zero) return false;
        try
        {
            if (DwmQueryThumbnailSourceSize(_thumb, out var s) != 0) return false;
            w = s.cx; h = s.cy;
            return true;
        }
        catch { return false; }
    }

    /// <summary>Прямоугольник в клиентских пикселях окна-хозяина. visible=false прячет миниатюру.</summary>
    public bool Update(int left, int top, int width, int height, bool visible, bool clientAreaOnly = true)
    {
        if (_thumb == IntPtr.Zero) return false;
        var p = new DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_VISIBLE | DWM_TNP_OPACITY | DWM_TNP_SOURCECLIENTAREAONLY,
            rcDestination = new RECT { left = left, top = top, right = left + width, bottom = top + height },
            opacity = 255,
            fVisible = visible,
            fSourceClientAreaOnly = clientAreaOnly, // PiP: без рамки и заголовка — только видео; переключатель окон: окно целиком
        };
        try { return DwmUpdateThumbnailProperties(_thumb, ref p) == 0; }
        catch { return false; }
    }

    public void Unregister()
    {
        if (_thumb == IntPtr.Zero) return;
        try { DwmUnregisterThumbnail(_thumb); } catch { }
        _thumb = IntPtr.Zero;
    }

    public void Dispose() => Unregister();

    /// <summary>Скругление углов окна-хозяина (Win11, DWMWA_WINDOW_CORNER_PREFERENCE=ROUND).
    /// DWM обрезает миниатюру по форме окна-хозяина, поэтому миниатюра получает те же скруглённые углы.
    /// На Win10 атрибута нет — вернёт false, углы останутся прямыми.</summary>
    public static bool RoundCorners(IntPtr host)
    {
        try
        {
            int pref = DWMWCP_ROUND;
            return DwmSetWindowAttribute(host, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int)) == 0;
        }
        catch { return false; }
    }

    private const int DWM_TNP_RECTDESTINATION = 0x1, DWM_TNP_OPACITY = 0x4, DWM_TNP_VISIBLE = 0x8,
        DWM_TNP_SOURCECLIENTAREAONLY = 0x10;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public int dwFlags;
        public RECT rcDestination;
        public RECT rcSource;
        public byte opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES p);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
}
