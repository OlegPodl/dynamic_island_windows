using System;

namespace DynamicIsland.Core;

/// <summary>показ погоды (чистые функции — покрыты тестами).</summary>
public static class WeatherView
{
    /// <summary>Шрифт значков: монохромные символы погоды есть в Segoe UI Symbol (цветные эмодзи WPF не рисует).</summary>
    public const string GlyphFont = "Segoe UI Symbol";

    /// <summary>На сколько шире свёрнутая пилюля, пока показана погода: иначе «+12°» теснит дату и CPU/RAM.</summary>
    public const double CompactExtraWidth = 64;

    public static string Glyph(WeatherKind kind, bool isDay) => kind switch
    {
        WeatherKind.Clear => isDay ? "☀" : "☾",            // ☀ / ☾
        WeatherKind.PartlyCloudy => isDay ? "⛅" : "☁",     // ⛅ / ☁
        WeatherKind.Cloudy => "☁",                              // ☁
        WeatherKind.Fog => "≋",                                 // ≋ (волны; штрихованный блок ▒ выглядел как сломанный значок)
        WeatherKind.Drizzle => "☂",                             // ☂
        WeatherKind.Rain => "☔",                                // ☔
        WeatherKind.Snow => "❄",                                // ❄
        WeatherKind.Thunder => "⚡",                             // ⚡
        _ => "°",                                               // °
    };

    /// <summary>«Облачно, +12°» — подсказка и строка в хабе.</summary>
    public static string Describe(WeatherNow w) => $"{w.Text}, {w.TempText}";

    /// <summary>Цвет ошибки под полем «Город» (Fluent SystemFillColorCritical): заметен и на светлом, и на тёмном фоне.</summary>
    public static System.Windows.Media.Color ErrorColor(bool light) =>
        light ? System.Windows.Media.Color.FromRgb(0xC4, 0x2B, 0x1C) : System.Windows.Media.Color.FromRgb(0xFF, 0x99, 0xA4);

    /// <summary>Поле «Город»: обрезаем пробелы, пусто — null (запасного города нет), не длиннее 60 символов.</summary>
    public static string? CleanCity(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return null;
        return t.Length <= 60 ? t : t[..60];
    }
}
