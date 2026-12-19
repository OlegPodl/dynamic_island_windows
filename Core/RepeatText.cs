namespace DynamicIsland.Core;

/// <summary>Значок склеенных уведомлений: «×3»; одно (или меньше) — значка нет, очень много — «×99+».</summary>
public static class RepeatText
{
    public const int Cap = 99;

    public static string? Badge(int repeat) => repeat <= 1 ? null : repeat > Cap ? $"×{Cap}+" : $"×{repeat}";
}
