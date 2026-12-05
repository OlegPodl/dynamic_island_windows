using System;

namespace DynamicIsland.Core;

/// <summary>Тема пилюли (TV-83): пара «цвет текста + цвет фона».</summary>
public readonly record struct PillTheme(string Name, byte TextR, byte TextG, byte TextB, byte BgR, byte BgG, byte BgB)
{
    public string TextHex => $"#{TextR:X2}{TextG:X2}{TextB:X2}";
}

/// <summary>
/// Готовые темы и фон под свой цвет (TV-83). В настройках хранится по-прежнему один TextColor, фон выводится из него:
/// старый выбор цвета сразу становится темой, миграция файла не нужна, белый по умолчанию остаётся на чёрном.
/// </summary>
public static class PillThemes
{
    /// <summary>Светлота фона под свой цвет текста.</summary>
    private const double CustomLightness = 0.10;

    public static readonly PillTheme[] Presets =
    {
        new("Белый",      0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x00),
        new("Серый",      0xD9, 0xD9, 0xD9, 0x23, 0x25, 0x2A),
        new("Жёлтый",     0xFF, 0xD6, 0x0A, 0x2E, 0x26, 0x00),
        new("Оранжевый",  0xFF, 0x9F, 0x0A, 0x35, 0x1B, 0x00),
        new("Красный",    0xFF, 0x6B, 0x6B, 0x33, 0x0D, 0x12),
        new("Розовый",    0xFF, 0x8F, 0xD8, 0x35, 0x0F, 0x2A),
        new("Фиолетовый", 0xBF, 0x8C, 0xFF, 0x1F, 0x11, 0x3D),
        new("Голубой",    0x64, 0xD2, 0xFF, 0x05, 0x24, 0x3A),
        new("Бирюзовый",  0x5E, 0xEA, 0xD4, 0x03, 0x2F, 0x2C),
        new("Зелёный",    0x7C, 0xFC, 0x8A, 0x0A, 0x2E, 0x12),
    };

    /// <summary>
    /// Тема для цвета текста: готовая — её пара; свой цвет — тёмный фон того же оттенка. Серый свой цвет
    /// и цвет, который на таком фоне не читается (тёмный текст), оставляют фон чёрным, как раньше.
    /// </summary>
    public static PillTheme For(byte r, byte g, byte b)
    {
        foreach (var p in Presets)
            if (p.TextR == r && p.TextG == g && p.TextB == b) return p;

        var black = new PillTheme("Свой", r, g, b, 0, 0, 0);
        var (h, s, _) = CoverAccent.ToHsl(r / 255.0, g / 255.0, b / 255.0);
        if (s < 0.12) return black;
        var (br, bg, bb) = CoverAccent.FromHsl(h, Math.Min(s, 0.7), CustomLightness);
        return CoverAccent.Contrast(CoverAccent.Luminance(r, g, b), CoverAccent.Luminance(br, bg, bb)) >= 4.5
            ? black with { BgR = br, BgG = bg, BgB = bb }
            : black;
    }
}
