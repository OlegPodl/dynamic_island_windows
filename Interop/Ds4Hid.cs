using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>
/// Чтение заряда DualShock 4 по HID (TV-43). Открываем устройство, один раз запрашиваем feature-отчёт 0x02 —
/// геймпад начинает слать расширенные отчёты 0x11 (до переподключения), читаем один такой отчёт и закрываем.
/// Никаких записей на геймпад (лампочка, вибрация), только чтение. Звать НЕ из UI-потока: ждёт до пары секунд.
/// </summary>
internal static class Ds4Hid
{
    private const int GENERIC_READ = unchecked((int)0x80000000), AccessFallback = 0x40000000, SHARE_RW = 3, OPEN_EXISTING = 3;
    private const int FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint WAIT_OBJECT_0 = 0;
    private static readonly IntPtr InvalidHandle = new(-1);

    /// <summary>Пути HID-интерфейсов подключённых DS4.</summary>
    public static List<string> FindPaths()
    {
        var res = new List<string>();
        HidD_GetHidGuid(out var g);
        var set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12 /* PRESENT | DEVICEINTERFACE */);
        if (set == InvalidHandle) return res;
        try
        {
            for (int i = 0; ; i++)
            {
                var id = new DeviceInterfaceData { cb = Marshal.SizeOf<DeviceInterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref id)) break;
                SetupDiGetDeviceInterfaceDetail(set, ref id, IntPtr.Zero, 0, out int req, IntPtr.Zero);
                // Ожидаемый ответ — ERROR_INSUFFICIENT_BUFFER (122) и разумный размер; иначе (устройство исчезло на лету) пропускаем:
                // без этой проверки блок нулевого размера получал бы запись за своими границами
                if (!IsValidDetailSize(req, Marshal.GetLastWin32Error())) continue;
                var buf = Marshal.AllocHGlobal(req);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6); // cbSize структуры детали
                    if (!SetupDiGetDeviceInterfaceDetail(set, ref id, buf, req, out _, IntPtr.Zero)) continue;
                    var path = Marshal.PtrToStringUni(buf + 4);
                    if (path == null) continue;
                    // Фильтр без открытия: VID/PID зашиты в путь («…_vid&0002054c_pid&09cc…» или «vid_054c&pid_09cc»)
                    if (PathIsDs4(path)) res.Add(path);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return res;
    }

    /// <summary>Размер буфера детали интерфейса годен: система просила буфер (ошибка 122) и размер вмещает cbSize + путь.</summary>
    internal static bool IsValidDetailSize(int required, int lastError) =>
        lastError == 122 && required >= 8 && required <= 4096;

    /// <summary>Путь принадлежит DS4: ищем VID и PID прямо в строке пути.</summary>
    internal static bool PathIsDs4(string path)
    {
        var p = path.ToLowerInvariant();
        if (!p.Contains("054c")) return false;
        return p.Contains("pid&05c4") || p.Contains("pid&09cc") || p.Contains("pid&0ba0")
            || p.Contains("pid_05c4") || p.Contains("pid_09cc") || p.Contains("pid_0ba0");
    }

    /// <summary>Читает заряд. false — не вышло (геймпад отключился, отчёт не пришёл за таймаут).</summary>
    public static bool TryReadBattery(string path, int timeoutMs, out int percent, out bool charging)
    {
        percent = 0; charging = false;
        var h = CreateFile(path, GENERIC_READ, SHARE_RW, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (h == InvalidHandle) return false;
        var ev = CreateEvent(IntPtr.Zero, true, false, null);
        var native = IntPtr.Zero;
        try
        {
            var feat = new byte[64]; feat[0] = 0x02;
            if (!HidD_GetFeature(h, feat, feat.Length))
            {
                // На части систем feature-запрос требует и права записи: повторяем один раз с ними (запись на геймпад по-прежнему не делаем)
                CloseHandle(h);
                h = CreateFile(path, GENERIC_READ | AccessFallback, SHARE_RW, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
                if (h == InvalidHandle) return false;
                HidD_GetFeature(h, feat, feat.Length);
            }
            // переключает геймпад в расширенный режим; результат не важен

            var deadline = Environment.TickCount64 + timeoutMs;
            // Буфер для асинхронного чтения — в неуправляемой памяти: сборщик мусора не сдвинет его, пока ввод-вывод в полёте
            native = Marshal.AllocHGlobal(547);
            var buf = new byte[547];
            while (Environment.TickCount64 < deadline)
            {
                var ov = new Overlapped { hEvent = ev };
                ResetEvent(ev);
                bool ok = ReadFile(h, native, buf.Length, out _, ref ov);
                if (!ok && Marshal.GetLastWin32Error() != 997 /* ERROR_IO_PENDING */) return false;
                if (!ok)
                {
                    int left = (int)Math.Max(1, deadline - Environment.TickCount64);
                    if (WaitForSingleObject(ev, (uint)left) != WAIT_OBJECT_0) { CancelIoEx(h, ref ov); GetOverlappedResult(h, ref ov, out _, true); return false; }
                }
                if (!GetOverlappedResult(h, ref ov, out int got, false)) return false;
                got = Math.Min(got, buf.Length);
                Marshal.Copy(native, buf, 0, got);
                if (Ds4Battery.TryParse(buf.AsSpan(0, got), out percent, out charging)) return true;
            }
            return false;
        }
        catch { return false; }
        finally { CloseHandle(ev); CloseHandle(h); if (native != IntPtr.Zero) Marshal.FreeHGlobal(native); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct DeviceInterfaceData { public int cb; public Guid g; public int fl; public IntPtr r; }
    [StructLayout(LayoutKind.Sequential)] private struct Overlapped { public IntPtr internalLow, internalHigh; public int offset, offsetHigh; public IntPtr hEvent; }

    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] private static extern bool HidD_GetFeature(IntPtr h, byte[] buf, int len);
    [DllImport("setupapi.dll")] private static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr p, int flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref DeviceInterfaceData id);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref DeviceInterfaceData id, IntPtr detail, int size, out int req, IntPtr dd);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateFile(string name, int access, int share, IntPtr sa, int disp, int flags, IntPtr t);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] private static extern IntPtr CreateEvent(IntPtr sa, bool manual, bool initial, string? name);
    [DllImport("kernel32.dll")] private static extern bool ResetEvent(IntPtr h);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadFile(IntPtr h, IntPtr buf, int len, out int read, ref Overlapped ov);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetOverlappedResult(IntPtr h, ref Overlapped ov, out int got, bool wait);
    [DllImport("kernel32.dll")] private static extern bool CancelIoEx(IntPtr h, ref Overlapped ov);
}
