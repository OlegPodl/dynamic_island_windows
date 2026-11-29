using System;
using System.Diagnostics;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>
/// TV-61: «Скриншот области» — то же, что Win+Shift+S. Свой захват экрана не пишем:
/// запускаем системную вырезку по URI ms-screenclip: (ноль CPU/RAM у пилюли).
/// </summary>
internal static class ScreenClip
{
    internal const string Uri = "ms-screenclip:";

    internal static ProcessStartInfo StartInfo() => new(Uri) { UseShellExecute = true };

    /// <summary>Запуск системной вырезки; ошибка — в журнал, наружу не выпускаем.</summary>
    public static bool Start(Func<ProcessStartInfo, IDisposable?>? start = null)
    {
        start ??= psi => Process.Start(psi);
        try
        {
            using var p = start(StartInfo());
            Log.Write("screenclip: started");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"screenclip: failed {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }
}
