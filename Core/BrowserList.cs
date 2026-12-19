using System;
using System.IO;

namespace DynamicIsland.Core;

/// <summary>Какие процессы считаем браузерами для «не прятать пилюлю на видео в браузере (F11)». По имени exe, а не по классу окна: класс Chrome_WidgetWin_1 носят и приложения на Electron.</summary>
public static class BrowserList
{
    private static readonly string[] Names =
    {
        "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "browser" /* Яндекс */, "arc",
    };

    /// <summary>Имя файла или полный путь процесса -> браузер ли это. Регистр не важен, расширение .exe необязательно.</summary>
    public static bool IsBrowser(string? exeNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(exeNameOrPath)) return false;
        string n;
        try { n = Path.GetFileNameWithoutExtension(exeNameOrPath.Trim()); } catch { return false; }
        return Array.Exists(Names, x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase));
    }
}
