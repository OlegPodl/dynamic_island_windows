using System;
using System.Runtime.InteropServices;
using System.Threading;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>
/// Буфер обмена напрямую через Win32 (TV-41): слушатель WM_CLIPBOARDUPDATE, чтение текста, запись текста.
/// Читаем только CF_UNICODETEXT и только если владелец копии не просил не запоминать её.
/// </summary>
internal static class ClipboardNative
{
    public const int WM_CLIPBOARDUPDATE = 0x031D;
    private const uint CF_UNICODETEXT = 13, GMEM_MOVEABLE = 0x0002;
    private const long MaxBytes = 2_000_000; // больше — это не «скопированная фраза», пропускаем

    public enum ReadStatus { Text, NoText, Excluded, Busy }

    public static bool AddListener(IntPtr hwnd) => AddClipboardFormatListener(hwnd);
    public static void RemoveListener(IntPtr hwnd) { try { RemoveClipboardFormatListener(hwnd); } catch { } }

    /// <summary>Читает текст из буфера. Busy — буфер занят другим приложением (после повторов).</summary>
    public static ReadStatus ReadText(IntPtr hwnd, out string? text)
    {
        text = null;
        if (!OpenWithRetry(hwnd)) return ReadStatus.Busy;
        try
        {
            if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return ReadStatus.NoText;
            bool exclude = false;
            foreach (var name in ClipboardHistory.ExcludeFormatNames)
                if (IsClipboardFormatAvailable(RegisterClipboardFormat(name))) { exclude = true; break; }
            int? canInclude = ReadDword(RegisterClipboardFormat("CanIncludeInClipboardHistory"));
            if (!ClipboardHistory.ShouldCapture(exclude, canInclude)) return ReadStatus.Excluded;

            var h = GetClipboardData(CF_UNICODETEXT);
            long size = h == IntPtr.Zero ? 0 : (long)GlobalSize(h);
            if (size < sizeof(char) || size > MaxBytes) return ReadStatus.NoText;
            var p = GlobalLock(h);
            if (p == IntPtr.Zero) return ReadStatus.NoText;
            try
            {
                // Читаем строго в пределах блока: чужая копия может быть без завершающего нуля
                var chars = new char[size / sizeof(char)];
                Marshal.Copy(p, chars, 0, chars.Length);
                text = ClipboardHistory.TextFromBlock(chars);
            }
            finally { GlobalUnlock(h); }
            return ReadStatus.Text;
        }
        finally { CloseClipboard(); }
    }

    /// <summary>Кладёт текст в буфер (вставка из истории по клику пользователя).</summary>
    public static bool WriteText(IntPtr hwnd, string text)
    {
        var bytes = (text.Length + 1) * 2;
        var h = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes);
        if (h == IntPtr.Zero) return false;
        var p = GlobalLock(h);
        if (p == IntPtr.Zero) { GlobalFree(h); return false; }
        Marshal.Copy((text + "\0").ToCharArray(), 0, p, text.Length + 1);
        GlobalUnlock(h);
        if (!OpenWithRetry(hwnd)) { GlobalFree(h); return false; }
        try
        {
            EmptyClipboard();
            if (SetClipboardData(CF_UNICODETEXT, h) == IntPtr.Zero) { GlobalFree(h); return false; }
            return true; // владелец теперь система
        }
        finally { CloseClipboard(); }
    }

    /// <summary>
    /// Кладёт текст с пометками «не запоминать» (TV-85): мимо истории пилюли, журнала Win+V и облачного буфера.
    /// Пометки ставятся до текста: не встали — текст не кладём вовсе.
    /// </summary>
    public static bool WritePrivateText(IntPtr hwnd, string text)
    {
        var h = Alloc((text + "\0").ToCharArray());
        if (h == IntPtr.Zero) return false;
        if (!OpenWithRetry(hwnd)) { GlobalFree(h); return false; }
        try
        {
            EmptyClipboard();
            foreach (var name in PrivateMarks)
            {
                var mark = Alloc(new char[2]); // DWORD 0
                uint format = RegisterClipboardFormat(name);
                if (mark == IntPtr.Zero || format == 0 || SetClipboardData(format, mark) == IntPtr.Zero)
                {
                    if (mark != IntPtr.Zero) GlobalFree(mark);
                    GlobalFree(h);
                    return false;
                }
            }
            if (SetClipboardData(CF_UNICODETEXT, h) == IntPtr.Zero) { GlobalFree(h); return false; }
            return true;
        }
        finally { CloseClipboard(); }
    }

    internal static readonly string[] PrivateMarks =
    {
        "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard",
    };

    private static IntPtr Alloc(char[] chars)
    {
        var h = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(chars.Length * sizeof(char)));
        if (h == IntPtr.Zero) return IntPtr.Zero;
        var p = GlobalLock(h);
        if (p == IntPtr.Zero) { GlobalFree(h); return IntPtr.Zero; }
        Marshal.Copy(chars, 0, p, chars.Length);
        GlobalUnlock(h);
        return h;
    }

    private static int? ReadDword(uint format)
    {
        if (format == 0 || !IsClipboardFormatAvailable(format)) return null;
        var h = GetClipboardData(format);
        if (h == IntPtr.Zero || (long)GlobalSize(h) < sizeof(int)) return null;
        var p = GlobalLock(h);
        if (p == IntPtr.Zero) return null;
        try { return Marshal.ReadInt32(p); }
        finally { GlobalUnlock(h); }
    }

    private static bool OpenWithRetry(IntPtr hwnd)
    {
        for (int i = 0; i < 5; i++)
        {
            if (OpenClipboard(hwnd)) return true;
            Thread.Sleep(10); // буфер на миг занят копирующим приложением
        }
        return false;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr mem);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr h);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr h);
}
