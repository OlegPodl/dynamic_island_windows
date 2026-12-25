using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>Список приложений меню «Пуск» из оболочки (shell:AppsFolder): имя и id, как их видит Windows. Вызывать из STA-потока.</summary>
internal static class AppsFolder
{
    private static readonly Guid FolderAppsFolder = new("1e87508d-89c2-42f0-8a7e-645a0f50ca58");
    private static readonly Guid BhidEnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");
    private static readonly Guid IidEnumShellItems = new("70629033-e363-4a28-a567-0db78006e6d7");
    private static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    private const uint SigdnNormalDisplay = 0, SigdnParentRelativeParsing = 0x80018001;
    private const int MaxItems = 5000; // страховка от бесконечного перечисления

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetParent(out IShellItem ppsi);
        [PreserveSig] int GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int GetAttributes(uint mask, out uint attrs);
        [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig] int Next(uint celt, out IShellItem item, out uint fetched);
        [PreserveSig] int Skip(uint celt);
        [PreserveSig] int Reset();
        [PreserveSig] int Clone(out IEnumShellItems e);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderItem(ref Guid rfid, uint flags, IntPtr token, ref Guid riid, out IShellItem item);

    public static List<StartApp> Enumerate()
    {
        var result = new List<StartApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IShellItem? folder = null;
        IEnumShellItems? en = null;
        try
        {
            var fid = FolderAppsFolder; var iid = IidShellItem;
            if (SHGetKnownFolderItem(ref fid, 0, IntPtr.Zero, ref iid, out folder) != 0 || folder == null) return result;
            var bhid = BhidEnumItems; var ienum = IidEnumShellItems;
            if (folder.BindToHandler(IntPtr.Zero, ref bhid, ref ienum, out var p) != 0 || p == IntPtr.Zero) return result;
            en = (IEnumShellItems)Marshal.GetObjectForIUnknown(p);
            Marshal.Release(p);
            while (result.Count < MaxItems && en.Next(1, out var item, out var got) == 0 && got == 1)
            {
                try
                {
                    if (item.GetDisplayName(SigdnNormalDisplay, out var name) != 0) continue;
                    if (item.GetDisplayName(SigdnParentRelativeParsing, out var id) != 0) continue;
                    name = SafeText.Clean(name, 128); id = id ?? "";
                    if (name.Length == 0 || !StartSearch.IsLaunchableId(id) || !seen.Add(id)) continue; // чужое имя без управляющих знаков, id только годный
                    result.Add(new StartApp(name, id));
                }
                finally { Marshal.ReleaseComObject(item); }
            }
        }
        finally
        {
            if (en != null) Marshal.ReleaseComObject(en);
            if (folder != null) Marshal.ReleaseComObject(folder);
        }
        return result;
    }
}
