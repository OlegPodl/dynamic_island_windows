using System;
using System.IO;

namespace DynamicIsland.Core;

/// <summary>
/// Простой журнал для отладки: %LocalAppData%\DynamicIsland\log.txt (при 256 КБ начинается заново).
/// Не рядом с exe: папка установки может быть недоступна для записи.
/// Папку можно переопределить переменной окружения DYNAMICISLAND_LOG_DIR (тесты и ручные прогоны
/// пишут туда, а не в журнал владельца).
/// </summary>
public static class Log
{
    public const string DirEnvVar = "DYNAMICISLAND_LOG_DIR";

    private static readonly object Lock = new();
    public static readonly string FilePath = ResolvePath(Environment.GetEnvironmentVariable(DirEnvVar));

    internal static string ResolvePath(string? overrideDir) => Path.Combine(
        string.IsNullOrWhiteSpace(overrideDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamicIsland")
            : overrideDir,
        "log.txt");

    public static void Write(string message)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 256 * 1024)
                    info.Delete();
                File.AppendAllText(FilePath, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // журнал не должен ронять приложение
        }
    }
}
