using System;
using System.IO;

namespace DynamicIsland.Core;

/// <summary>
/// Простой журнал для отладки: %LocalAppData%\DynamicIsland\log.txt (при 256 КБ начинается заново).
/// Не рядом с exe: папка установки может быть недоступна для записи.
/// </summary>
public static class Log
{
    private static readonly object Lock = new();
    public static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DynamicIsland", "log.txt");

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
