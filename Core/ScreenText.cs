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

/// <summary>Распознанное слово и его прямоугольник в кадре.</summary>
public readonly record struct OcrToken(string Text, double X, double Y, double Width, double Height);

/// <summary>Чистые правила распознавания текста с экрана (TV-85). Покрыто тестами.</summary>
public static class ScreenTextRules
{
    /// <summary>Область крупнее не распознаём (два монитора 4K с запасом): кадр целиком лежит в памяти.</summary>
    public const long MaxPixels = 40_000_000;

    /// <summary>До этой площади увеличиваем вдвое: мелкий интерфейсный шрифт без этого читается с ошибками (замер: 12 px).</summary>
    public const long UpscaleMaxPixels = 2_000_000;

    public static bool IsValidSize(int width, int height) => width > 0 && height > 0 && (long)width * height <= MaxPixels;

    /// <summary>Годится ли область движку: проверяем до захвата, чтобы не держать в памяти кадр, который он не возьмёт.</summary>
    public static bool IsValidSize(int width, int height, int maxSide) => IsValidSize(width, height) && width <= maxSide && height <= maxSide;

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

    // ---------- Второй проход английским: русский движок отдельное латинское слово читает кириллическими двойниками ----------
    // («banana» → «Ьапапа»). Заменяем только подозрительные слова и только на правдоподобное английское из того же места.

    private const string Lookalikes = "авекмнопрстухиьАВЕКМНОПРСТУХИЬ";

    private static bool IsCyrillic(char c) => c is >= '\u0400' and <= '\u04FF';
    private static bool IsLatin(char c) => char.IsAsciiLetter(c);

    /// <summary>Все кириллические буквы слова — двойники латинских.</summary>
    private static bool OnlyLookalikes(string w) => w.Any(IsCyrillic) && w.All(c => !IsCyrillic(c) || Lookalikes.Contains(c));

    /// <summary>
    /// Слово под вопросом: из одних двойников и при этом по-русски невозможное (начинается с Ь/ь, смешаны алфавиты)
    /// либо стоит в строке, где есть латинские слова и нет явно русских.
    /// </summary>
    public static bool IsSuspect(string word, IReadOnlyList<OcrToken> line)
    {
        if (LatinIl(word)) return true;
        if (word.Count(char.IsLetter) < 2 || !OnlyLookalikes(word)) return false;
        if (word.Any(char.IsDigit)) return true; // «ехатр1е»: двойники и цифра вместо «l»
        if (word[0] is 'ь' or 'Ь' || word.Any(IsLatin)) return true;
        return line.Any(t => t.Text.Count(IsLatin) >= 2 && !t.Text.Any(IsCyrillic))
            && !line.Any(t => t.Text.Any(IsCyrillic) && !OnlyLookalikes(t.Text));
    }

    /// <summary>Латинское слово с заглавной I перед строчной («Iazy» вместо «lazy»): l и I в шрифте неразличимы.</summary>
    private static bool LatinIl(string w) =>
        w.Length >= 3 && w.All(IsLatin) && Enumerable.Range(0, w.Length - 1).Any(i => w[i] == 'I' && char.IsLower(w[i + 1]));

    public static bool NeedsLatinPass(IReadOnlyList<IReadOnlyList<OcrToken>> lines) =>
        lines.Any(l => l.Any(t => IsSuspect(t.Text, l)));

    /// <summary>Строки русского прохода, где подозрительные слова заменены английскими с того же места.</summary>
    public static IEnumerable<string> MergeLatin(IReadOnlyList<IReadOnlyList<OcrToken>> lines, IReadOnlyList<OcrToken> english) =>
        lines.Select(line => string.Join(" ", line.Select(t =>
            IsSuspect(t.Text, line) && english.FirstOrDefault(e => SamePlace(t, e) && Plausible(t.Text, e.Text)).Text is { } better
                ? better : t.Text)));

    private static bool SamePlace(OcrToken a, OcrToken b)
    {
        double x = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
        double y = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
        return x >= 0.6 * Math.Max(a.Width, b.Width) && y >= 0.5 * Math.Min(a.Height, b.Height);
    }

    /// <summary>
    /// Английское чтение годится: кириллицы нет, цифр внутри нет, а заглавные там же, где в русском чтении
    /// («на» английский читает как «Ha» — регистр не сходится, оставляем русское). Ь не в счёт: так читается «b».
    /// </summary>
    private static bool Plausible(string russian, string english)
    {
        if (!english.Any(IsLatin) || english.Any(c => char.IsDigit(c) || (char.IsLetter(c) && !IsLatin(c)))) return false;
        var a = russian.Where(c => char.IsLetter(c) || c is '0' or '1').ToArray();
        var b = english.Where(char.IsLetter).ToArray();
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i] is not ('ь' or 'Ь' or 'I' or 'l' or '0' or '1') && char.IsUpper(a[i]) != char.IsUpper(b[i])) return false;
        return true;
    }

    /// <summary>Строки распознавания → текст для буфера: по строке на строку экрана.</summary>
    public static ScreenTextResult FromLines(IEnumerable<string> lines)
    {
        var text = string.Join("\r\n", lines.Select(l => l.Trim()).Where(l => l.Length > 0));
        return text.Length == 0 ? ScreenTextResult.Of(ScreenTextStatus.NoText) : new(ScreenTextStatus.Ok, text);
    }
}
