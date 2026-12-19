using System.Globalization;
using System.Text;

namespace DynamicIsland.Core;

/// <summary>Чужие строки (имя приложения, id уведомления) перед записью в настройки, журнал и сводки: без управляющих и невидимых символов, с предельной длиной.</summary>
public static class SafeText
{
    public const int MaxAppId = 256, MaxAppName = 128;

    /// <summary>
    /// Убирает управляющие (в том числе переводы строк), форматные (направление текста, нулевая ширина), разделители строк/абзацев
    /// и неразобранные суррогаты; обрезает до max символов (пара суррогатов не рвётся); пробелы по краям срезает.
    /// </summary>
    public static string Clean(string? s, int max)
    {
        if (string.IsNullOrEmpty(s) || max <= 0) return "";
        var sb = new StringBuilder(System.Math.Min(s.Length, max));
        for (int i = 0; i < s.Length && sb.Length < max; i++)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    if (sb.Length + 2 <= max) sb.Append(c).Append(s[i + 1]);
                    i++; // пара обработана целиком (не влезла — выбрасываем, не рвём)
                }
                continue; // одиночный верхний суррогат — выбрасываем, следующий символ не трогаем
            }
            if (char.IsLowSurrogate(c)) continue;
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse) continue;
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }
}
