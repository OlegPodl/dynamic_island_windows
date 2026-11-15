using System;
using System.IO;

namespace DynamicIsland.Core;

/// <summary>
/// Простой журнал для отладки: %LocalAppData%\DynamicIsland\log.txt (при 256 КБ начинается заново).
/// Не рядом с exe: папка установки может быть недоступна для записи.
/// Путь не берётся из окружения: хук наследует env Claude Code, а его может задать проектный
/// .claude/settings.json чужого репозитория (журнал и удаление при ротации ушли бы в любую папку).
/// Тесты уводят журнал через RedirectForTests (internal, виден только сборке тестов).
/// </summary>
public static class Log
{
    private static readonly object Lock = new();

    public static readonly string DefaultPath = ComputeDefaultPath();

    internal static string ComputeDefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamicIsland", "log.txt");

    public static string FilePath { get; private set; } = DefaultPath;

    internal static void RedirectForTests(string dir) => FilePath = Path.Combine(dir, "log.txt");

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
