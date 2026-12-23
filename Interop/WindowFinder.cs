using System;
using System.Runtime.InteropServices;
using System.Text;

namespace DynamicIsland.Interop;

/// <summary>
/// Ищет окно по AppUserModelId. Браузеры на Chromium (Chrome, Яндекс, Opera и т.д.) отдают в медиа-API
/// хэш вроде "8078EDAC3916F4D1", и этот же ID записан в свойствах их окон.
/// </summary>
internal static class WindowFinder
{
    public static IntPtr FindByAppId(string appId, string? titleHint)
    {
        IntPtr best = IntPtr.Zero, any = IntPtr.Zero;
        string? hint = string.IsNullOrWhiteSpace(titleHint) ? null : Shorten(titleHint);

        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            var id = GetAppId(hwnd);
            if (id == null || !id.Equals(appId, StringComparison.OrdinalIgnoreCase)) return true;

            if (any == IntPtr.Zero) any = hwnd;
            if (hint != null && GetTitle(hwnd).Contains(hint, StringComparison.OrdinalIgnoreCase))
            {
                best = hwnd; // окно, где активна вкладка с этим треком
                return false;
            }
            return true;
        }, IntPtr.Zero);

        return best != IntPtr.Zero ? best : any;
    }

    /// <summary>Самое короткое название, по которому ищем окно: «Hi» совпадёт с чем угодно.</summary>
    internal const int MinHintLength = 6;

    /// <summary>
    /// Годится ли окно запасному поиску: заголовок содержит название И окно принадлежит браузеру. Название трека задаёт
    /// чужой (сайт, ID3), заголовок любого окна подделать можно, а процесс — нет (TV-123, CWE-451).
    /// </summary>
    internal static bool TitleMatches(string windowTitle, string? titleHint, bool ownerIsBrowser)
    {
        if (!ownerIsBrowser || string.IsNullOrWhiteSpace(titleHint)) return false;
        var hint = Shorten(titleHint);
        return hint.Length >= MinHintLength && windowTitle.Contains(hint, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Запасной вариант: видимое окно БРАУЗЕРА, в заголовке которого есть это название (вкладка YouTube и т.п.).</summary>
    public static IntPtr FindByTitle(string? titleHint)
    {
        if (string.IsNullOrWhiteSpace(titleHint) || Shorten(titleHint).Length < MinHintLength) return IntPtr.Zero;
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && GetTitle(hwnd).Contains(Shorten(titleHint), StringComparison.OrdinalIgnoreCase)
                && TitleMatches(GetTitle(hwnd), titleHint, FullscreenState.IsBrowserPid((int)GetProcessId(hwnd))))
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static uint GetProcessId(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid;
    }

    /// <summary>Первые ~24 символа названия: в заголовке окна браузер может обрезать или дополнить текст.</summary>
    private static string Shorten(string s)
    {
        s = s.Trim();
        return s.Length > 24 ? s[..24] : s;
    }

    private static string GetTitle(IntPtr hwnd)
    {
        int len = GetWindowTextLength(hwnd);
        if (len <= 0) return "";
        var sb = new StringBuilder(len + 1);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static string? GetAppId(IntPtr hwnd)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null)
            return null;

        try
        {
            var key = PKEY_AppUserModel_ID;
            if (store.GetValue(ref key, out var pv) != 0)
                return null;
            try
            {
                return pv.vt == VT_LPWSTR && pv.ptr != IntPtr.Zero ? Marshal.PtrToStringUni(pv.ptr) : null;
            }
            finally
            {
                PropVariantClear(ref pv);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    // ---------- interop ----------

    private const ushort VT_LPWSTR = 31;

    private static readonly PropertyKey PKEY_AppUserModel_ID =
        new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct PropertyKey
    {
        public readonly Guid fmtid;
        public readonly uint pid;
        public PropertyKey(Guid fmtid, uint pid) { this.fmtid = fmtid; this.pid = pid; }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr ptr;
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PropertyKey pkey);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant pv);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant pv);
        [PreserveSig] int Commit();
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? propertyStore);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);
}
