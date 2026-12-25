using System;

namespace DynamicIsland.Core;

/// <summary>Тексты и сроки предложения «Копировать код». Сам код на экран не выводится — только длина и имя приложения.</summary>
public static class OtpView
{
    public static readonly TimeSpan OfferShown = TimeSpan.FromSeconds(12), ResultShown = TimeSpan.FromSeconds(3);
    public const string Glyph = "\uE72E"; // замок (Segoe Fluent Icons)

    /// <summary>Маска по длине кода: «••••••».</summary>
    public static string Mask(int length) => new string('\u2022', Math.Clamp(length, 0, OtpCode.MaxDigits));

    public static string Title(string appName) => string.IsNullOrWhiteSpace(appName) ? "Код подтверждения" : "Код из «" + appName.Trim() + "»";

    public static string OfferBody(int length) => Mask(length) + "  ·  нажмите, чтобы скопировать";

    public static string CopiedBody => "Скопировано · сотрётся из буфера через " + (int)OtpCode.ClipboardLifetime.TotalSeconds + " с";

    public const string FailedBody = "Не удалось скопировать — буфер занят";

    /// <summary>Предложение можно показать поверх свёрнутой пилюли или поверх обычного уведомления, но не поверх раскрытой пилюли.</summary>
    public static bool CanShow(bool dormant, bool expanded) => !dormant && !expanded;
}
