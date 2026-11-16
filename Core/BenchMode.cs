using System;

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
    public static string Scoped(string name) => IsOn ? name + ".Bench" : name;

    /// <summary>Для тестов: источник переменных окружения подставляется.</summary>
    public static bool IsOnIn(Func<string, string?> env)
    {
        var v = env(Variable)?.Trim();
        return v is "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
    }
}
