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

    /// <summary>Узкая плитка: «ОЗУ 13,7/15,8 ГБ» (без «из»); единицы разные — полная форма с «/».</summary>
    public static string HubRamShort(long used, long total)
    {
        string u = Bytes(used), t = Bytes(total);
        int iu = u.LastIndexOf(' '), it = t.LastIndexOf(' ');
        if (iu > 0 && it > 0 && u[(iu + 1)..] == t[(it + 1)..]) u = u[..iu];
        return $"ОЗУ {u}/{t}";
    }

    /// <summary>Плитка хаба: частота процессора — «ЦП 3,6 ГГц»; 0 (система не ответила) — «ЦП …».</summary>
    public static string HubCpuLine(int mhz) =>
        mhz <= 0 ? "ЦП …" : "ЦП " + (mhz / 1000.0).ToString("F1", Ru) + " ГГц";

    /// <summary>
    /// Конец дуги кольца-прогресса: от 12 часов по часовой, длина = процент (0..100, мусор прижимается).
    /// Full — 100%: дугой окружность не нарисовать (начало = конец), рисуется целое кольцо; Empty — 0%, дуги нет.
    /// </summary>
    public static (double X, double Y, bool Large, bool Full, bool Empty) RingArc(double percent, double cx, double cy, double r)
    {
        double p = double.IsNaN(percent) ? 0 : Math.Clamp(percent, 0, 100);
        double a = p / 100.0 * 2 * Math.PI;
        return (cx + r * Math.Sin(a), cy - r * Math.Cos(a), p > 50, p >= 99.5, p < 0.5);
    }

    /// <summary>
    /// Раскладка плитки «Нагрузка»: ширина плитки -> (показывать ли текст ОЗУ/ЦП, ширина блока колец).
    /// Кольца целиком (82 = 38+6+38) вмещаются при любой ширине: в узкой плитке кольца сверху, подпись под ними (Wide=false).
    /// </summary>
    public static (bool Wide, double RingsWidth) LoadTileLayout(double tileWidth)
    {
        const double natural = 82, pad = 22, gap = 8, textMin = 60;
        double inner = double.IsNaN(tileWidth) ? 0 : tileWidth - pad;
        if (inner >= natural + gap + textMin) return (true, natural);
        return (false, Math.Clamp(inner, 20, natural));
    }

    /// <summary>«C: 332 ГБ св. из 465 ГБ».</summary>
    public static string Disk(string name, long free, long total) => $"{name} {Bytes(free)} св. из {Bytes(total)}";
}
