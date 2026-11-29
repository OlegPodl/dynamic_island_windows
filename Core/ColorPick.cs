using System;
using System.Globalization;

namespace DynamicIsland.Core;

/// <summary>Цвет, снятый пипеткой (TV-68): R, G, B 0..255.</summary>
public readonly record struct PickedColor(byte R, byte G, byte B)
{
    /// <summary>«#1E90FF» — верхний регистр, как принято в CSS/дизайн-инструментах.</summary>
    public string Hex => string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}");

    /// <summary>«rgb(30, 144, 255)».</summary>
    public string Rgb => string.Create(CultureInfo.InvariantCulture, $"rgb({R}, {G}, {B})");

    /// <summary>Из COLORREF Win32 (0x00BBGGRR).</summary>
    public static PickedColor FromColorRef(uint colorRef) =>
        new((byte)(colorRef & 0xFF), (byte)((colorRef >> 8) & 0xFF), (byte)((colorRef >> 16) & 0xFF));

    /// <summary>Тёмный ли цвет (для подписи поверх образца: белым или чёрным). Яркость по Rec. 709.</summary>
    public bool IsDark => 0.2126 * R + 0.7152 * G + 0.0722 * B < 128;
}
