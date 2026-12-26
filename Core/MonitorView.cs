using System;
using System.Collections.Generic;
using System.Globalization;

namespace DynamicIsland.Core;

/// <summary>Подписи и график подробного экрана монитора. Чистые функции — покрыты тестами.</summary>
public static class MonitorView
{
    private static readonly CultureInfo Ru = new("ru-RU");

    /// <summary>«6,9 ГБ»; меньше гигабайта — «512 МБ».</summary>
    public static string Bytes(long b)
    {
        if (b < 0) b = 0;
        double gb = b / 1073741824.0;
        if (gb >= 1) return gb.ToString(gb >= 100 ? "F0" : "F1", Ru) + " ГБ";
        return (b / 1048576.0).ToString("F0", Ru) + " МБ";
    }

    /// <summary>Скорость сети: «0 Б/с», «12 КБ/с», «1,3 МБ/с».</summary>
    public static string Rate(long bytesPerSec)
    {
        if (bytesPerSec < 1024) return Math.Max(0, bytesPerSec) + " Б/с";
        if (bytesPerSec < 1048576) return (bytesPerSec / 1024.0).ToString("F0", Ru) + " КБ/с";
        return (bytesPerSec / 1048576.0).ToString("F1", Ru) + " МБ/с";
    }

    /// <summary>«5д 22ч», «3ч 10м», «12м».</summary>
    public static string Uptime(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalDays >= 1) return $"{(int)t.TotalDays}д {t.Hours}ч";
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}ч {t.Minutes}м";
        return $"{(int)t.TotalMinutes}м";
    }

    /// <summary>«12%»; мусор (NaN, вне 0..100) прижимается к границам.</summary>
    public static string Percent(double v) =>
        (double.IsNaN(v) ? 0 : Math.Clamp(v, 0, 100)).ToString("F0", CultureInfo.InvariantCulture) + "%";

    /// <summary>Точки графика (x = индекс, y = 100 − значение), чтобы большой процент был вверху. Пусто — графика нет.</summary>
    public static IReadOnlyList<(double X, double Y)> Spark(IReadOnlyList<double> history)
    {
        var pts = new List<(double, double)>(history.Count);
        for (int i = 0; i < history.Count; i++)
        {
            double v = double.IsNaN(history[i]) ? 0 : Math.Clamp(history[i], 0, 100);
            pts.Add((i, 100 - v));
        }
        // Одна точка рисуется нулевой длины — дублируем, чтобы линия была видна
        if (pts.Count == 1) pts.Add((1, pts[0].Item2));
        return pts;
    }

    /// <summary>Плитка хаба: «ОЗУ 6,9 ГБ из 15,9 ГБ».</summary>
    public static string HubRam(long used, long total) => $"ОЗУ {Bytes(used)} из {Bytes(total)}";

    /// <summary>Плитка хаба: строка про процессор в количестве («потоков 3 100 · процессов 210»). Легко заменить (напр. на частоту).</summary>
    public static string HubCpuLine(int threads, int processes) =>
        $"ЦП: потоков {threads.ToString("N0", Ru)} · процессов {processes.ToString("N0", Ru)}";

    /// <summary>«C: 332 ГБ св. из 465 ГБ».</summary>
    public static string Disk(string name, long free, long total) => $"{name} {Bytes(free)} св. из {Bytes(total)}";
}
