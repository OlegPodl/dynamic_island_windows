using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using DynamicIsland.Core;
using Microsoft.Win32;

namespace DynamicIsland.Services;

/// <summary>
/// Делает то же, что Windows при клике по уведомлению: берёт из уведомления его launch-аргументы
/// и передаёт их приложению через его COM-активатор (так Telegram открывает нужный чат).
///
/// API UserNotification аргументы не отдаёт, поэтому они читаются из базы уведомлений Windows
/// (%LocalAppData%\Microsoft\Windows\Notifications\wpndatabase.db) через встроенный в Windows winsqlite3.dll.
/// Всё выполняется только по клику, в простое ничего не происходит.
/// </summary>
internal static class NotificationActivator
{
    public static bool TryActivate(uint notificationId, string appId, string? title)
    {
        if (string.IsNullOrEmpty(appId)) return false;

        var payload = ReadPayload(notificationId, appId, title);
        if (payload == null)
        {
            Log.Write($"activate {notificationId}: payload not found");
            return false;
        }

        string? launch = null, activationType = null;
        try
        {
            var root = XDocument.Parse(payload).Root;
            launch = root?.Attribute("launch")?.Value;
            activationType = root?.Attribute("activationType")?.Value;
        }
        catch (Exception ex)
        {
            Log.Write($"activate {notificationId}: bad payload ({ex.Message})");
            return false;
        }

        if (string.IsNullOrEmpty(launch))
        {
            Log.Write($"activate {notificationId}: no launch args");
            return false;
        }

        AllowSetForegroundWindow(ASFW_ANY); // разрешаем приложению вывести своё окно на передний план

        // Уведомление-ссылка: просто открываем URI
        if (string.Equals(activationType, "protocol", StringComparison.OrdinalIgnoreCase))
        {
            Log.Write($"activate {notificationId}: protocol {launch}");
            Process.Start(new ProcessStartInfo(launch) { UseShellExecute = true });
            return true;
        }

        var clsid = FindActivatorClsid(appId);
        if (clsid == null)
        {
            Log.Write($"activate {notificationId}: no activator CLSID for {appId}");
            return false;
        }

        object? instance = null;
        try
        {
            var type = Type.GetTypeFromCLSID(clsid.Value, throwOnError: true)!;
            instance = Activator.CreateInstance(type);
            var callback = (INotificationActivationCallback)instance!;
            callback.Activate(appId, launch, IntPtr.Zero, 0);
            Log.Write($"activate {notificationId}: COM {clsid} ok");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"activate {notificationId}: COM {clsid} failed ({ex.Message})");
            return false;
        }
        finally
        {
            if (instance != null && Marshal.IsComObject(instance))
                Marshal.ReleaseComObject(instance);
        }
    }

    // ---------- чтение XML уведомления из базы Windows ----------

    private static string? ReadPayload(uint notificationId, string appId, string? title)
    {
        var dbPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Microsoft\Windows\Notifications\wpndatabase.db");
        if (!File.Exists(dbPath)) return null;

        IntPtr db = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(Utf8(dbPath), out db, SQLITE_OPEN_READONLY, IntPtr.Zero) != SQLITE_OK)
            {
                Log.Write("activate: cannot open wpndatabase.db");
                return null;
            }
            sqlite3_busy_timeout(db, 500);

            // 1. По Id уведомления (обычно совпадает с UserNotification.Id) и приложению
            var byId = Query(db,
                "SELECT n.Payload FROM Notification n JOIN NotificationHandler h ON h.RecordId = n.HandlerId " +
                "WHERE n.Id = ?1 AND h.PrimaryId = ?2",
                notificationId, appId).FirstOrDefault();
            if (byId != null) return byId;

            // 2. Последние уведомления этого приложения, в которых есть заголовок
            var recent = Query(db,
                "SELECT n.Payload FROM Notification n JOIN NotificationHandler h ON h.RecordId = n.HandlerId " +
                "WHERE h.PrimaryId = ?2 ORDER BY n.ArrivalTime DESC LIMIT 30",
                notificationId, appId).ToList();
            if (!string.IsNullOrEmpty(title))
            {
                var match = recent.FirstOrDefault(p => p.Contains(System.Security.SecurityElement.Escape(title) ?? title, StringComparison.Ordinal)
                                                     || p.Contains(title, StringComparison.Ordinal));
                if (match != null) return match;
            }
            return recent.FirstOrDefault();
        }
        catch (Exception ex)
        {
            Log.Write($"activate: db error ({ex.Message})");
            return null;
        }
        finally
        {
            if (db != IntPtr.Zero) sqlite3_close(db);
        }
    }

    private static IEnumerable<string> Query(IntPtr db, string sql, long id, string appId)
    {
        var results = new List<string>();
        if (sqlite3_prepare_v2(db, Utf8(sql), -1, out var stmt, IntPtr.Zero) != SQLITE_OK)
        {
            Log.Write($"activate: prepare failed: {Marshal.PtrToStringUTF8(sqlite3_errmsg(db))}");
            return results;
        }
        try
        {
            if (sql.Contains("?1")) sqlite3_bind_int64(stmt, 1, id);
            sqlite3_bind_text16(stmt, 2, appId, -1, SQLITE_TRANSIENT);
            while (sqlite3_step(stmt) == SQLITE_ROW)
            {
                int len = sqlite3_column_bytes(stmt, 0);
                var ptr = sqlite3_column_blob(stmt, 0);
                if (len <= 0 || ptr == IntPtr.Zero) continue;
                var bytes = new byte[len];
                Marshal.Copy(ptr, bytes, 0, len);
                results.Add(DecodePayload(bytes));
            }
        }
        finally
        {
            sqlite3_finalize(stmt);
        }
        return results;
    }

    private static string DecodePayload(byte[] bytes)
    {
        // Обычно UTF-8; на всякий случай распознаём UTF-16
        bool utf16 = bytes.Length > 1 && bytes[1] == 0;
        var text = utf16 ? Encoding.Unicode.GetString(bytes) : Encoding.UTF8.GetString(bytes);
        return text.TrimStart('﻿').TrimEnd('\0');
    }

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s + "\0");

    // ---------- ярлыки меню «Пуск»: имя приложения и COM-активатор ----------

    private sealed record ShortcutInfo(string Name, Guid? ActivatorClsid, string LinkPath, string? TargetPath);

    private static readonly object ShortcutLock = new();
    private static Dictionary<string, ShortcutInfo>? _shortcuts;

    /// <summary>Имя ярлыка приложения в меню «Пуск» (например, «Яндекс Музыка» для ru.yandex.desktop.music).</summary>
    public static string? GetShortcutName(string appId) =>
        GetShortcuts().TryGetValue(appId, out var info) ? info.Name : null;

    /// <summary>Ярлык приложения в меню «Пуск» и путь к его exe (если ярлык указывает на файл).</summary>
    public static (string Link, string? Target)? GetShortcutPaths(string appId) =>
        GetShortcuts().TryGetValue(appId, out var info) ? (info.LinkPath, info.TargetPath) : null;

    private static Guid? FindActivatorClsid(string appId) =>
        FromRegistry(appId) ?? (GetShortcuts().TryGetValue(appId, out var info) ? info.ActivatorClsid : null);

    private static Guid? FromRegistry(string appId)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\AppUserModelId\{appId}");
            if (key?.GetValue("CustomActivator") is string s && Guid.TryParse(s, out var g))
                return g;
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Один раз читает все ярлыки меню «Пуск» и запоминает их AppUserModelId.
    /// Классические приложения (Telegram и т.д.) указывают в ярлыке и свой ID, и COM-активатор уведомлений.
    /// </summary>
    private static Dictionary<string, ShortcutInfo> GetShortcuts()
    {
        lock (ShortcutLock)
        {
            if (_shortcuts != null) return _shortcuts;

            var result = new Dictionary<string, ShortcutInfo>(StringComparer.OrdinalIgnoreCase);
            var roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            };

            foreach (var root in roots.Where(Directory.Exists))
            {
                IEnumerable<string> links;
                try { links = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories).ToList(); }
                catch { continue; }

                foreach (var lnk in links)
                {
                    var iid = typeof(IPropertyStore).GUID;
                    if (SHGetPropertyStoreFromParsingName(lnk, IntPtr.Zero, 0, ref iid, out var store) != 0 || store == null)
                        continue;
                    try
                    {
                        var idKey = PKEY_AppUserModel_ID;
                        if (store.GetValue(ref idKey, out var pv) != 0) continue;
                        string? id;
                        try { id = pv.vt == VT_LPWSTR ? Marshal.PtrToStringUni(pv.ptr) : null; }
                        finally { PropVariantClear(ref pv); }
                        if (string.IsNullOrEmpty(id) || result.ContainsKey(id)) continue;

                        Guid? clsid = null;
                        var clsidKey = PKEY_AppUserModel_ToastActivatorCLSID;
                        if (store.GetValue(ref clsidKey, out var pv2) == 0)
                        {
                            try
                            {
                                if (pv2.vt == VT_CLSID && pv2.ptr != IntPtr.Zero)
                                    clsid = Marshal.PtrToStructure<Guid>(pv2.ptr);
                            }
                            finally { PropVariantClear(ref pv2); }
                        }

                        string? target = null;
                        var targetKey = PKEY_Link_TargetParsingPath;
                        if (store.GetValue(ref targetKey, out var pv3) == 0)
                        {
                            try { target = pv3.vt == VT_LPWSTR ? Marshal.PtrToStringUni(pv3.ptr) : null; }
                            finally { PropVariantClear(ref pv3); }
                        }

                        result[id] = new ShortcutInfo(Path.GetFileNameWithoutExtension(lnk), clsid, lnk, target);
                    }
                    catch { }
                    finally
                    {
                        Marshal.ReleaseComObject(store);
                    }
                }
            }

            Log.Write($"shortcuts: {result.Count} with AppUserModelId");
            _shortcuts = result;
            return result;
        }
    }

    // ---------- interop ----------

    private const int ASFW_ANY = -1;
    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);

    [ComImport]
    [Guid("53E31837-6600-4A81-9395-75CFFE746F94")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INotificationActivationCallback
    {
        void Activate([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
                      [MarshalAs(UnmanagedType.LPWStr)] string invokedArgs,
                      IntPtr data, uint count);
    }

    private const ushort VT_LPWSTR = 31;
    private const ushort VT_CLSID = 72;

    private static readonly PropertyKey PKEY_AppUserModel_ID =
        new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
    private static readonly PropertyKey PKEY_Link_TargetParsingPath =
        new(new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), 2);
    private static readonly PropertyKey PKEY_AppUserModel_ToastActivatorCLSID =
        new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 26);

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

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(string pszPath, IntPtr pbc, int flags, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? ppv);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    // winsqlite3.dll входит в Windows 10/11
    private const int SQLITE_OK = 0;
    private const int SQLITE_ROW = 100;
    private const int SQLITE_OPEN_READONLY = 0x00000001;
    private static readonly IntPtr SQLITE_TRANSIENT = new(-1);

    [DllImport("winsqlite3.dll")] private static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int nBytes, out IntPtr stmt, IntPtr tail);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_bind_int64(IntPtr stmt, int index, long value);
    [DllImport("winsqlite3.dll", CharSet = CharSet.Unicode)] private static extern int sqlite3_bind_text16(IntPtr stmt, int index, string value, int nBytes, IntPtr destructor);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_step(IntPtr stmt);
    [DllImport("winsqlite3.dll")] private static extern IntPtr sqlite3_column_blob(IntPtr stmt, int col);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_column_bytes(IntPtr stmt, int col);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport("winsqlite3.dll")] private static extern IntPtr sqlite3_errmsg(IntPtr db);
}
