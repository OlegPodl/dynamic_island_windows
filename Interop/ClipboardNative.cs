using System;
using System.Runtime.InteropServices;
using System.Threading;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>
/// Буфер обмена напрямую через Win32: слушатель WM_CLIPBOARDUPDATE, чтение текста, запись текста.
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

    /// <summary>Как <see cref="WriteText"/>, но с метками «не запоминать»: ни история пилюли, ни Win+V код не сохранят.</summary>
    public static bool WriteSecretText(IntPtr hwnd, string text)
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
            SetMarker(RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"), 1);
            SetMarker(RegisterClipboardFormat("CanIncludeInClipboardHistory"), 0);
            SetMarker(RegisterClipboardFormat("CanUploadToCloudClipboard"), 0);
            return true;
        }
        finally { CloseClipboard(); }
    }

    private static void SetMarker(uint format, int value)
    {
        if (format == 0) return;
        var h = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)sizeof(int));
        if (h == IntPtr.Zero) return;
        var p = GlobalLock(h);
        if (p == IntPtr.Zero) { GlobalFree(h); return; }
        Marshal.WriteInt32(p, value);
        GlobalUnlock(h);
        if (SetClipboardData(format, h) == IntPtr.Zero) GlobalFree(h);
    }

    /// <summary>Очищает буфер, только если в нём до сих пор ровно этот текст: чужую копию не стираем.</summary>
    public static bool ClearIfText(IntPtr hwnd, string text)
    {
        // При выходе окно пилюли уже уничтожено (OpenClipboard даёт 1400) — тогда открываем буфер без владельца: стереть так можно
        if (!OpenWithRetry(hwnd) && !OpenWithRetry(IntPtr.Zero)) return false;
        try
        {
            if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return false;
            var h = GetClipboardData(CF_UNICODETEXT);
            if (h == IntPtr.Zero) return false;
            long size = (long)GlobalSize(h);
            var p = GlobalLock(h);
            if (p == IntPtr.Zero) return false;
            string current;
            try
            {
                int chars = (int)Math.Min(size / 2, text.Length + 2); // длиннее кода — это уже чужой текст
                var buf = new char[chars];
                Marshal.Copy(p, buf, 0, chars);
                current = ClipboardHistory.TextFromBlock(buf);
            }
            finally { GlobalUnlock(h); }
            if (!string.Equals(current, text, StringComparison.Ordinal)) return false;
            return EmptyClipboard();
        }
        finally { CloseClipboard(); }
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
