using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Строка «наушники и заряд» для главного экрана (TV-42ui). Чистая функция — покрыта тестами.</summary>
public static class BtView
{
    public const int MaxDevices = 2, MaxNameLength = 14;

    /// <summary>«Name 80% · Name2 55%». Устройства без процента не показываем (Windows его не отдаёт — сказать нечего).
    /// null — показывать нечего, строка скрыта.</summary>
    public static string? Format(IReadOnlyList<BtDevice> devices)
    {
        var parts = devices
            .Where(d => d.Percent is >= 0 and <= 100)
            .Take(MaxDevices)
            .Select(d => Short(d.Name) + " " + d.Percent + "%")
            .ToList();
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>Самый низкий заряд среди устройств с известным процентом: «45%» для плитки хаба (TV-52). null — показывать нечего.</summary>
    public static string? Lowest(IReadOnlyList<BtDevice> devices)
    {
        int? min = null;
        foreach (var d in devices)
            if (d.Percent is >= 0 and <= 100 && (min == null || d.Percent < min)) min = d.Percent;
        return min == null ? null : min + "%";
    }

    private static string Short(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) return "Bluetooth";
        return name.Length <= MaxNameLength ? name : name[..(MaxNameLength - 1)] + "…";
    }
}
