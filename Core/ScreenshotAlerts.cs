using System;
using System.IO;

namespace DynamicIsland.Core;

public enum ShotAlert { Copied, Saved }

/// <summary>
/// «Скриншот скопирован / сохранён»: чистая логика без Win32. Содержимое картинок и файлов не читаем:
/// для буфера достаточно знать, что в нём есть картинка, для папки — имя нового файла.
/// </summary>
public sealed class ShotAlertGate
{
    /// <summary>Не чаще одного сообщения за это время: PrintScreen/Снип шлёт пачку событий буфера, Снип ещё и сохраняет файл.</summary>
    public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private DateTime _last = DateTime.MinValue;

    /// <summary>Показывать ли это событие сейчас. Победившее запоминается во времени now.</summary>
    public bool Accept(DateTime now)
    {
        lock (_gate)
        {
            if (_last != DateTime.MinValue && now - _last < MinGap && now >= _last) return false;
            _last = now;
            return true;
        }
    }

    /// <summary>Снимок экрана Win+Shift+S / «Ножницы» или любая другая картинка в буфере. Проверено вживую на Win11:
    /// снимок ставит картинку (CF_BITMAP/DIB/DIBV5/PNG) вместе с файловыми форматами «FileGroupDescriptorW» и «Shell IDList Array»
    /// (владелец буфера — svchost, по имени процесса не отличить); картинка из обычного приложения (WinForms SetImage и т.п.)
    /// этих форматов не ставит. Различаем по формату, не открывая буфер.</summary>
    public static bool IsScreenshotClip(bool hasImage, bool hasFileGroupDescriptor) => hasImage && hasFileGroupDescriptor;

    /// <summary>Итоговый файл-картинка, а не временный/частичный (.tmp, .part, .crdownload, скрытые/служебные имена).</summary>
    public static bool IsScreenshotFile(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        var name = Path.GetFileName(fileName);
        if (name.Length == 0 || name.StartsWith('.') || name.StartsWith('~')) return false;
        return Path.GetExtension(name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp";
    }

    public static (string Title, string Body, string Glyph) Text(ShotAlert a, string? fileName = null) => a switch
    {
        ShotAlert.Copied => ("Скриншот скопирован", "Изображение в буфере обмена", ""),
        _ => ("Скриншот сохранён", string.IsNullOrEmpty(fileName) ? "Папка «Снимки экрана»" : SafeText.Clean(Path.GetFileName(fileName), 260), ""),
    };
}
