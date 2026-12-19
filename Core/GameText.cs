using System;
using System.Linq;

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
        var n = string.IsNullOrWhiteSpace(name) ? "Игра" : name.Trim();
        if (n.Any(char.IsControl)) n = string.Join(" ", n.Split(n.Where(char.IsControl).Distinct().ToArray(), StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (n.Length == 0) n = "Игра";
        return n.Length <= MaxName ? n : n[..(MaxName - 1)] + "…";
    }

    /// <summary>Идёт сессия: «Имя · 1 ч 20 мин».</summary>
    public static string Live(string? name, TimeSpan elapsed, bool paused = false) => $"{(paused ? "⏸ " : "")}{ShortName(name)} · {Duration(elapsed)}";

    /// <summary>Итог после выхода: «Имя — 1 ч 20 мин».</summary>
    public static string Final(string? name, TimeSpan total) => $"{ShortName(name)} — {Duration(total)}";
}
