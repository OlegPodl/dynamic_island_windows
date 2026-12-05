using System;
using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

public enum ScreenTextStatus { Ok, NoText, NoLanguage, Failed }

/// <summary>Итог распознавания области экрана (TV-85). Text непустой только при Ok.</summary>
public readonly record struct ScreenTextResult(ScreenTextStatus Status, string Text)
{
    public static ScreenTextResult Of(ScreenTextStatus status) => new(status, "");
}

/// <summary>Чистые правила распознавания текста с экрана (TV-85). Покрыто тестами.</summary>
public static class ScreenTextRules
{
    /// <summary>Область крупнее не распознаём (два монитора 4K с запасом): кадр целиком лежит в памяти.</summary>
    public const long MaxPixels = 40_000_000;

    /// <summary>До этой площади увеличиваем вдвое: мелкий интерфейсный шрифт без этого читается с ошибками (замер: 12 px).</summary>
    public const long UpscaleMaxPixels = 2_000_000;

    /// <summary>После кадра крупнее возвращаем память системе (замер: 4K держал +33 МБ до агрессивной сборки).</summary>
    public const long TrimAfterPixels = 1_000_000;

    public static bool IsValidSize(int width, int height) => width > 0 && height > 0 && (long)width * height <= MaxPixels;

    /// <summary>Во сколько раз увеличить кадр перед распознаванием; maxSide — предел движка по стороне.</summary>
    public static int Scale(int width, int height, int maxSide) =>
        (long)width * height <= UpscaleMaxPixels && Math.Max(width, height) * 2L <= maxSide ? 2 : 1;

    /// <summary>
    /// Каким движком читать: русский читает и кириллицу, и латиницу (замер: английский кириллицу превращает в кашу);
    /// нет его — язык профиля, дальше любой установленный. null — языков распознавания нет.
    /// </summary>
    public static string? PickLanguage(IReadOnlyList<string> installed, string? profile) =>
        installed.FirstOrDefault(t => t.Equals("ru", StringComparison.OrdinalIgnoreCase) || t.StartsWith("ru-", StringComparison.OrdinalIgnoreCase))
        ?? (profile != null && installed.Contains(profile) ? profile : installed.FirstOrDefault());

    /// <summary>Строки распознавания → текст для буфера: по строке на строку экрана.</summary>
    public static ScreenTextResult FromLines(IEnumerable<string> lines)
    {
        var text = string.Join("\r\n", lines.Select(l => l.Trim()).Where(l => l.Length > 0));
        return text.Length == 0 ? ScreenTextResult.Of(ScreenTextStatus.NoText) : new(ScreenTextStatus.Ok, text);
    }
}
