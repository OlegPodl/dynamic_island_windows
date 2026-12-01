using System;
using System.IO;

namespace DynamicIsland.Core;

/// <summary>
/// Стендовый запуск копии пилюли (замеры, скриншоты): DYNAMICISLAND_BENCH=1.
/// Такая копия не трогает автозапуск владельца в реестре и не занимает глобальное сочетание клавиш.
/// Раньше стендовые копии читали общий settings.json с AutoStart=true и переписывали HKCU\…\Run на себя.
/// </summary>
public static class BenchMode
{
    public const string Variable = "DYNAMICISLAND_BENCH";

    public static bool IsOn => IsOnIn(Environment.GetEnvironmentVariable);

    /// <summary>Стендовая копия живёт рядом с пилюлей владельца: свои имена мьютекса и канала.</summary>
    public static string Scoped(string name) => IsOn ? name + ".Bench" + Suffix(Environment.GetEnvironmentVariable) : name;

    /// <summary>DYNAMICISLAND_BENCH_ID: несколько стендов рядом (у разных ролей) не делят мьютекс и канал. Только буквы и цифры, до 16 знаков.</summary>
    public static string Suffix(Func<string, string?> env)
    {
        var id = env("DYNAMICISLAND_BENCH_ID")?.Trim();
        if (string.IsNullOrEmpty(id) || id.Length > 16) return "";
        foreach (var c in id) if (!char.IsAsciiLetterOrDigit(c)) return "";
        return "." + id;
    }

    /// <summary>Папка стендовой копии во временной каталоге: её settings.json, weather.json и log.txt (TV-81) — файлы владельца не трогаются.</summary>
    public static string Dir => Path.Combine(Path.GetTempPath(), "DynamicIsland.Bench" + Suffix(Environment.GetEnvironmentVariable));

    /// <summary>Для тестов: источник переменных окружения подставляется.</summary>
    public static bool IsOnIn(Func<string, string?> env)
    {
        var v = env(Variable)?.Trim();
        return v is "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
    }
}
