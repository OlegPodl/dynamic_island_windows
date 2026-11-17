using System;

namespace DynamicIsland.Core;

/// <summary>
/// Заряд геймпада DualShock 4 из HID-отчёта (TV-43). Чистая логика без Win32 — покрыта тестами.
/// По Bluetooth заряд есть только в расширенном отчёте 0x11: байт 32, биты 0-3 — уровень, бит 4 — кабель (зарядка).
/// </summary>
public static class Ds4Battery
{
    public const ushort SonyVendorId = 0x054C;
    public const byte ExtendedReportId = 0x11;
    public const int BatteryByteIndex = 32, MinReportLength = 33;

    /// <summary>DS4 первого (05C4) и второго (09CC) поколения, а также ключ-адаптер (0BA0).</summary>
    public static bool IsDs4(ushort vendorId, ushort productId) =>
        vendorId == SonyVendorId && (productId == 0x05C4 || productId == 0x09CC || productId == 0x0BA0);

    /// <summary>Похоже ли имя Bluetooth-устройства на DualShock 4: по Bluetooth он называется «Wireless Controller».</summary>
    public static bool LooksLikeDs4(string? name) =>
        name != null && (name.Trim().Equals("Wireless Controller", StringComparison.OrdinalIgnoreCase)
            || name.Contains("DUALSHOCK", StringComparison.OrdinalIgnoreCase));

    /// <summary>Разбор отчёта. false — это не расширенный отчёт или он короткий/мусорный.</summary>
    public static bool TryParse(ReadOnlySpan<byte> report, out int percent, out bool charging)
    {
        percent = 0; charging = false;
        if (report.Length < MinReportLength || report[0] != ExtendedReportId) return false;
        byte b = report[BatteryByteIndex];
        int level = b & 0x0F;
        charging = (b & 0x10) != 0;
        // От батареи уровень 0..8, при кабеле 0..11 (по описанию отчёта)
        int max = charging ? 11 : 8;
        percent = Math.Min(100, level * 100 / max);
        return true;
    }
}
