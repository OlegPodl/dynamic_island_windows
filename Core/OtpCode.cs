using System;
using System.Text.RegularExpressions;

namespace DynamicIsland.Core;

/// <summary>Код подтверждения (2FA, вход, платёж), найденный в тексте уведомления.</summary>
public sealed record OtpOffer(string Code, string AppName, DateTime ShownUtc)
{
    /// <summary>Код никогда не попадает в журнал и сводки: ToString скрывает его.</summary>
    public override string ToString() => $"OtpOffer(app={AppName}, len={Code.Length})";
}

/// <summary>
/// Разбор уведомления «Ваш код: 123456». Работает только по самому тексту уведомления, без сети и без хранения.
/// Цифры берутся лишь рядом со словом-признаком (code, код, otp, пароль…), чтобы не принимать за код год, сумму, время, телефон.
/// </summary>
public static class OtpCode
{
    public const int MinDigits = 4, MaxDigits = 8, MaxScan = 500;
    /// <summary>Сколько предложение висит в пилюле и сколько код лежит в буфере после копирования.</summary>
    public static readonly TimeSpan OfferLifetime = TimeSpan.FromSeconds(60), ClipboardLifetime = TimeSpan.FromSeconds(30);

    private static readonly string[] Keywords =
    {
        "code", "otp", "passcode", "password", "verif", "confirm", "security", "login", "log in", "sign in", "sign-in", "signin",
        "2fa", "pin", "one-time", "one time", "token", "authenticat",
        "код", "пароль", "подтвержд", "одноразов", "вход", "парол",
        "kod", "kodu", "hasło",
    };

    // 123456 | 123-456 | 123 456 | G-123456 (префикс Google отбрасывается)
    private static readonly Regex Candidate = new(@"(?<![\w+])(?:[A-Za-z]-)?(?<d>\d{3}[ -]\d{3}|\d{4,8})(?![\w])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(50));

    /// <summary>Код из заголовка и текста уведомления или null, если там нет кода подтверждения.</summary>
    public static string? Find(string? title, string? body)
    {
        var text = SafeText.Clean((title ?? "") + " " + (body ?? ""), MaxScan);
        if (text.Length == 0) return null;
        var lower = text.ToLowerInvariant();

        var keyPos = new System.Collections.Generic.List<(int start, int end)>();
        foreach (var k in Keywords)
            for (int i = lower.IndexOf(k, StringComparison.Ordinal); i >= 0; i = lower.IndexOf(k, i + k.Length, StringComparison.Ordinal))
                keyPos.Add((i, i + k.Length));
        if (keyPos.Count == 0) return null;

        string? best = null;
        int bestDist = int.MaxValue;
        try
        {
            foreach (Match m in Candidate.Matches(text))
            {
                var g = m.Groups["d"];
                var digits = g.Value.Replace(" ", "").Replace("-", "");
                if (digits.Length < MinDigits || digits.Length > MaxDigits) continue;
                if (LooksLikeOther(text, g.Index, g.Length, digits)) continue;
                int dist = int.MaxValue;
                foreach (var (s, e) in keyPos)
                    dist = Math.Min(dist, g.Index >= e ? g.Index - e : s - (g.Index + g.Length));
                if (dist < 0) dist = 0;
                if (dist < bestDist) { bestDist = dist; best = digits; }
            }
        }
        catch (RegexMatchTimeoutException) { return null; }
        return best;
    }

    /// <summary>Год, сумма, процент, время, дата, телефон: цифры, которые не код.</summary>
    private static bool LooksLikeOther(string text, int index, int length, string digits)
    {
        char before = PrevNonSpace(text, index), after = NextNonSpace(text, index + length);
        if ("$€£₽¥#№%".IndexOf(before) >= 0 || "$€£₽¥%".IndexOf(after) >= 0) return true; // сумма, номер заказа, процент
        char next = index + length < text.Length ? text[index + length] : ' ';
        char prev = index > 0 ? text[index - 1] : ' ';
        if ((next is ':' or '.' or ',' or '/') && index + length + 1 < text.Length && char.IsDigit(text[index + length + 1])) return true; // 12:30, 3.14, 12/05
        if ((prev is ':' or '.' or ',' or '/') && index >= 2 && char.IsDigit(text[index - 2])) return true;
        if (digits.Length == 4 && int.Parse(digits) is >= 1900 and <= 2100 && !AfterKeyword(text.Substring(0, index))) return true; // год (но «code 2024» и «код: 2024» — код)
        var rest = text.Substring(index + length).TrimStart().ToLowerInvariant();
        foreach (var unit in new[] { "руб", "usd", "eur", "pln", "грн", "rub", "kč", "zł", "р.", "$", "min", "мин", "сек", "sec", "км", "kg", "кг" })
            if (rest.StartsWith(unit, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Перед числом сразу слово-признак (допустимы двоеточие, тире, «is», «это»).</summary>
    private static bool AfterKeyword(string before)
    {
        var t = before.ToLowerInvariant().TrimEnd(' ', ':', '-', '–', '=').Trim();
        foreach (var w in new[] { " is", " это", " —" }) if (t.EndsWith(w, StringComparison.Ordinal)) t = t[..^w.Length].TrimEnd();
        foreach (var k in Keywords) if (t.EndsWith(k, StringComparison.Ordinal)) return true;
        return false;
    }

    private static char PrevNonSpace(string s, int i) { for (i--; i >= 0; i--) if (s[i] != ' ') return s[i]; return ' '; }
    private static char NextNonSpace(string s, int i) { for (; i < s.Length; i++) if (s[i] != ' ') return s[i]; return ' '; }
}
