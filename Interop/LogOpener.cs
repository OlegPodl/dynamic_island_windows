using System;
using System.Diagnostics;
using System.IO;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>«Открыть журнал» из настроек: показывает log.txt программой пользователя по умолчанию для .txt. Ничего не держит открытым.</summary>
internal static class LogOpener
{
    /// <summary>Возвращает false, если открыть не удалось (нет обработчика .txt, нет прав) — ошибку не бросает.</summary>
    public static bool Open()
    {
        try
        {
            var path = Log.FilePath;
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.AppendAllText(path, "");
            }
            using var p = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }
}
