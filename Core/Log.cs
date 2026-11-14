using System;
using System.IO;

namespace DynamicIsland.Core;

/// <summary>Простой журнал для отладки: log.txt рядом с exe (при 256 КБ начинается заново).</summary>
public static class Log
{
    private static readonly object Lock = new();
    private static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "log.txt");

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
