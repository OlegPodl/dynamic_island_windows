using System;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Поиск по настройкам (TV-142): регистр и «ё/е» не важны, все слова запроса должны встретиться в заголовке или подписи карточки.</summary>
public static class SettingsSearch
{
    public static string Normalize(string? s) =>
        (s ?? "").Trim().ToLowerInvariant().Replace('ё', 'е');

    /// <summary>Пустой запрос подходит всему. Иначе — каждое слово запроса есть в тексте карточки.</summary>
    public static bool Matches(string? query, string? haystack)
    {
        var words = Normalize(query).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return true;
        var h = Normalize(haystack);
        return words.All(w => h.Contains(w, StringComparison.Ordinal));
    }

    public static bool IsEmpty(string? query) => Normalize(query).Length == 0;
}
