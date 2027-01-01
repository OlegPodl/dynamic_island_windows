using System;
using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Строка экрана «Экранное время»: имя (как текст), подпись времени и доля полоски (0..1, от самой длинной).</summary>
public readonly record struct ScreenTimeLine(string Name, string Time, double Fraction);

/// <summary>Подписи и расчёты экрана экранного времени (TV-139ui): чистые функции, без UI.</summary>
public static class ScreenTimeView
{
    public const int TopApps = 5, TopGames = 3;

    /// <summary>«3 ч 12 м», «48 м», «<1 м» (есть, но меньше минуты), «0 м».</summary>
    public static string Duration(long seconds)
    {
        if (seconds <= 0) return "0 м";
        if (seconds < 60) return "<1 м";
        long m = seconds / 60;
        return m < 60 ? $"{m} м" : m % 60 == 0 ? $"{m / 60} ч" : $"{m / 60} ч {m % 60} м";
    }

    /// <summary>Текст плитки хаба: «Экран · 3 ч 12 м»; учёт выключен — «Экран · выкл».</summary>
    public static string TileText(bool enabled, long todaySeconds) =>
        !enabled ? "Экран · выкл" : "Экран · " + Duration(todaySeconds);

    public static string PeriodTitle(int days) => days >= 7 ? "за неделю" : "за сегодня";

    /// <summary>Строки списка: полоска — доля от самой длинной строки (не меньше 4%, чтобы короткая была видна).</summary>
    public static IReadOnlyList<ScreenTimeLine> Lines(IReadOnlyList<ScreenTimeRow> rows)
    {
        long max = rows.Count == 0 ? 0 : rows.Max(r => r.Seconds);
        return rows.Select(r => new ScreenTimeLine(DisplayName(r.Name), Duration(r.Seconds),
            max <= 0 ? 0 : Math.Clamp((double)r.Seconds / max, 0.04, 1))).ToList();
    }

    /// <summary>Только отображение (TV-178): explorer (без учёта регистра, с .exe или без) показываем как «Система»; журнал не меняется.</summary>
    public static string DisplayName(string name)
    {
        var n = name.Trim();
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        return n.Equals("explorer", StringComparison.OrdinalIgnoreCase) ? "Система" : name;
    }

    /// <summary>Подпись под итогом: «всего за сегодня» и «из них игры 48 м», если игры были.</summary>
    public static string Subtitle(int days, long gamesSeconds) =>
        "всего " + PeriodTitle(days) + (gamesSeconds > 0 ? " · из них игры " + Duration(gamesSeconds) : "");

    public static string Day(int days) => days >= 7 ? "Неделя" : "Сегодня";
}
