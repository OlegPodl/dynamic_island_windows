using System;
using System.IO;

namespace DynamicIsland.Core;

/// <summary>Где должен лежать exe помощника перехвата (TV-148). Пилюля подключается к каналу, только если сервер — именно этот файл.</summary>
public static class KeyHelperLocator
{
    public const string BenchPathVariable = "DYNAMICISLAND_KEYHELPER_PATH";

    /// <summary>
    /// Рабочий путь — защищённая папка (Program Files\DynamicIsland): обычный процесс туда писать не может, иначе подмена exe дала бы права администратора.
    /// В стендовом режиме (DYNAMICISLAND_BENCH=1) путь можно задать переменной окружения — только для проверки. null — помощника нет.
    /// </summary>
    public static string? ExpectedPath(Func<string, string?> env, bool bench, string programFiles)
    {
        if (bench && env(BenchPathVariable) is { Length: > 0 } p && Path.IsPathRooted(p)) return Path.GetFullPath(p);
        if (string.IsNullOrWhiteSpace(programFiles)) return null;
        return Path.Combine(programFiles, "DynamicIsland", KeyHelperProtocol.HelperExeName);
    }

    public static bool SamePath(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) &&
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}
