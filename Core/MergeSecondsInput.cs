namespace DynamicIsland.Core;

/// <summary>Разбор поля «Склеивать повторы за N с»: число 0…120; пусто или мусор — null (оставить прежнее).</summary>
public static class MergeSecondsInput
{
    public static int? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!int.TryParse(text.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)) return null;
        return System.Math.Clamp(n, 0, NotificationPolicy.MaxMergeSeconds);
    }

    /// <summary>Новый список отключённых: id включённого приложения убираем, отключённого — добавляем (без повторов, регистр id не важен); пустой список — null.</summary>
    public static string[]? Toggle(string[]? muted, string id, bool enabled)
    {
        var list = new System.Collections.Generic.List<string>();
        foreach (var m in muted ?? System.Array.Empty<string>())
            if (!string.Equals(m, id, System.StringComparison.OrdinalIgnoreCase)) list.Add(m);
        if (!enabled) list.Add(id);
        return list.Count == 0 ? null : list.ToArray();
    }
}
