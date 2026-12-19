using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DynamicIsland.Core;

/// <summary>Тексты для игровой сессии в свёрнутой пилюле: «1 ч 20 мин», имя с усечением, итог.</summary>
public static class GameText
{
    public const int MaxName = 14;

    public static string Duration(TimeSpan t)
    {
        int m = (int)Math.Max(0, t.TotalMinutes);
        int h = m / 60;
        return h == 0 ? $"{m} мин" : m % 60 == 0 ? $"{h} ч" : $"{h} ч {m % 60} мин";
    }

    public static string ShortName(string? name)
    {
        var sb = new StringBuilder();
        foreach (var c in name ?? "")
        {
            var cat = char.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.Format) continue; // направление текста (U+202E и др.), нулевой ширины
            sb.Append(cat is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? ' ' : c);
        }
        var n = string.Join(" ", sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (n.Length == 0) return "Игра";
        var e = StringInfo.GetTextElementEnumerator(n);
        int count = 0;
        var heads = new System.Collections.Generic.List<string>();
        while (e.MoveNext()) { heads.Add((string)e.Current); count++; }
        return count <= MaxName ? n : string.Concat(heads.Take(MaxName - 1)) + "…";
    }

    /// <summary>Идёт сессия: «Имя · 1 ч 20 мин».</summary>
    public static string Live(string? name, TimeSpan elapsed, bool paused = false) => $"{(paused ? "⏸ " : "")}{ShortName(name)} · {Duration(elapsed)}";

    /// <summary>Итог после выхода: «Имя — 1 ч 20 мин».</summary>
    public static string Final(string? name, TimeSpan total) => $"{ShortName(name)} — {Duration(total)}";
}
