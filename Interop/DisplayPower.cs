using System;
using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

/// <summary>
/// Уведомление «монитор погас / зажёгся» (GUID_CONSOLE_DISPLAY_STATE).
/// Пока экран выключен, пилюле незачем рисовать анимации и тикать таймерами.
/// </summary>
internal static class DisplayPower
{
    public const int WM_POWERBROADCAST = 0x0218;
    public const int PBT_POWERSETTINGCHANGE = 0x8013;

    private static Guid GUID_CONSOLE_DISPLAY_STATE = new("6FE69556-704A-47A0-8F24-C28D936FDA47");
    private const int DEVICE_NOTIFY_WINDOW_HANDLE = 0;

    // POWERBROADCAST_SETTING: Guid PowerSetting (16 байт), DWORD DataLength (4), BYTE Data[] (с 20-го байта)
    private const int DataLengthOffset = 16;
    private const int DataOffset = 20;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSettingGuid, int flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    public static IntPtr Register(IntPtr hwnd) =>
        RegisterPowerSettingNotification(hwnd, ref GUID_CONSOLE_DISPLAY_STATE, DEVICE_NOTIFY_WINDOW_HANDLE);

    public static void Unregister(IntPtr handle)
    {
        if (handle != IntPtr.Zero) UnregisterPowerSettingNotification(handle);
    }

    /// <summary>Разбирает WM_POWERBROADCAST: true/false — экран включён/выключен, null — не наше сообщение.</summary>
    public static bool? TryParse(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg != WM_POWERBROADCAST || wParam.ToInt32() != PBT_POWERSETTINGCHANGE || lParam == IntPtr.Zero)
            return null;
        // Сообщение может прислать и чужой процесс с мусорным lParam — читаем безопасно (SafeMemory), не падаем
        var buf = new byte[DataOffset + sizeof(int)];
        if (!SafeMemory.TryRead(lParam, buf)) return null;
        if (new Guid(buf.AsSpan(0, 16)) != GUID_CONSOLE_DISPLAY_STATE) return null;
        if (BitConverter.ToInt32(buf, DataLengthOffset) < sizeof(int)) return null;
        return BitConverter.ToInt32(buf, DataOffset) != 0; // 0 — выключен, 1 — включён, 2 — затемнён
    }
}
