using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Interop;

/// <summary>
/// Значок программы для переключателя окон (TV-143). Только HICON, чужой код не загружаем:
/// 1) значок самого окна (WM_GETICON с таймаутом — зависшее окно не вешает нас; потом значок класса);
/// 2) иначе значок файла программы через SHGetFileInfo (только чтение значка по пути).
/// Значок окна принадлежит окну — его не уничтожаем; значок файла уничтожаем сразу после копирования в картинку.
/// Результат — замороженная картинка (копия пикселей): никаких дескрипторов после вызова не остаётся.
/// </summary>
internal static class WindowIcon
{
    public static ImageSource? Get(IntPtr hwnd, string? exePath)
    {
        try
        {
            var h = FromWindow(hwnd);
            if (h != IntPtr.Zero) return ToImage(h, destroy: false);
            if (!string.IsNullOrWhiteSpace(exePath) && System.IO.Path.IsPathRooted(exePath))
            {
                var info = new SHFILEINFO();
                if (SHGetFileInfo(exePath, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON) != IntPtr.Zero && info.hIcon != IntPtr.Zero)
                    return ToImage(info.hIcon, destroy: true);
            }
        }
        catch (Exception ex) { Core.Log.Write($"window icon failed: {ex.GetType().Name}"); }
        return null;
    }

    private static IntPtr FromWindow(IntPtr hwnd)
    {
        foreach (var kind in new IntPtr[] { (IntPtr)ICON_BIG, (IntPtr)ICON_SMALL2, (IntPtr)ICON_SMALL })
            if (SendMessageTimeout(hwnd, WM_GETICON, kind, IntPtr.Zero, SMTO_ABORTIFHUNG | SMTO_BLOCK, 80, out var r) != IntPtr.Zero && r != IntPtr.Zero) return r;
        var c = GetClassLongPtr(hwnd, GCLP_HICON);
        return c;
    }

    private static ImageSource? ToImage(IntPtr hIcon, bool destroy)
    {
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        finally { if (destroy) DestroyIcon(hIcon); }
    }

    private const uint WM_GETICON = 0x007F, SMTO_ABORTIFHUNG = 0x2, SMTO_BLOCK = 0x1;
    private const int ICON_SMALL = 0, ICON_BIG = 1, ICON_SMALL2 = 2, GCLP_HICON = -14;
    private const uint SHGFI_ICON = 0x100, SHGFI_LARGEICON = 0x0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("user32.dll", SetLastError = false)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] private static extern IntPtr GetClassLongPtr(IntPtr hWnd, int index);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, uint size, uint flags);
}
