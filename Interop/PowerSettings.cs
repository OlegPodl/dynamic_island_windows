using System;
using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

/// <summary>
/// Уведомления об изменении числовой настройки питания (WM_POWERBROADCAST / PBT_POWERSETTINGCHANGE):
/// яркость текущего монитора, процент заряда, источник питания. Без опроса — сообщения шлёт Windows.
/// </summary>
internal static class PowerSettings
{
    public static readonly Guid MonitorBrightness = new("8FFEE2C6-2D01-46BE-ADB9-398ADDC5B4FF"); // GUID_VIDEO_CURRENT_MONITOR_BRIGHTNESS, 0..100
    public static readonly Guid BatteryPercent = new("A7AD8041-B45A-4CAE-87A3-EECBB468A9E1");     // GUID_BATTERY_PERCENTAGE_REMAINING, 0..100
    public static readonly Guid AcDcSource = new("5D3E9A59-E9D5-4B00-A6BD-FF34FF516548");         // GUID_ACDC_POWER_SOURCE: 0 сеть, 1 батарея, 2 ИБП

    private const int WM_POWERBROADCAST = 0x0218, PBT_POWERSETTINGCHANGE = 0x8013;
    // POWERBROADCAST_SETTING: Guid (16 байт), DWORD DataLength (4), BYTE Data[] (с 20-го)
    private const int DataLengthOffset = 16, DataOffset = 20;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid guid, int flags);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    public static IntPtr Register(IntPtr hwnd, Guid setting) => RegisterPowerSettingNotification(hwnd, ref setting, 0);

    public static void Unregister(IntPtr handle)
    {
        if (handle != IntPtr.Zero) UnregisterPowerSettingNotification(handle);
    }

    /// <summary>Разбирает WM_POWERBROADCAST с настройкой, значение которой — DWORD. false — не наше сообщение.
    /// Сообщение может прислать и чужой процесс с мусорным lParam: читаем через ReadProcessMemory (на плохом адресе он
    /// вернёт false, а не уронит пилюлю AccessViolation).</summary>
    public static bool TryParse(int msg, IntPtr wParam, IntPtr lParam, out Guid setting, out int value)
    {
        setting = Guid.Empty; value = 0;
        if (msg != WM_POWERBROADCAST || wParam.ToInt64() != PBT_POWERSETTINGCHANGE || lParam == IntPtr.Zero) return false;
        var buf = new byte[DataOffset + sizeof(int)];
        if (!ReadProcessMemory(GetCurrentProcess(), lParam, buf, buf.Length, out var read) || (long)read != buf.Length) return false;
        if (BitConverter.ToInt32(buf, DataLengthOffset) < sizeof(int)) return false; // длину проверяем до значения
        setting = new Guid(buf.AsSpan(0, 16));
        value = BitConverter.ToInt32(buf, DataOffset);
        return true;
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out UIntPtr read);

    /// <summary>Что значит присланное значение: процент заряда или источник питания (true — от сети/ИБП, false — от батареи).</summary>
    public static (int? Percent, bool? OnAc) Interpret(Guid setting, int value)
    {
        if (setting == BatteryPercent) return (Math.Clamp(value, 0, 100), null);
        if (setting == AcDcSource) return (null, value != 1);
        return (null, null);
    }
}
