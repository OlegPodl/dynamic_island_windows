using System;
using System.Globalization;

namespace DynamicIsland.Core;

/// <summary>TV-67ui: показ погоды (чистые функции — покрыты тестами).</summary>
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
        WeatherKind.Fog => "▒",                                 // ▒
        WeatherKind.Drizzle => "☂",                             // ☂
        WeatherKind.Rain => "☔",                                // ☔
        WeatherKind.Snow => "❄",                                // ❄
        WeatherKind.Thunder => "⚡",                             // ⚡
        _ => "°",                                               // °
    };

    /// <summary>«Облачно, +12°» — подсказка и строка в хабе.</summary>
    public static string Describe(WeatherNow w) => $"{w.Text}, {w.TempText}";

    /// <summary>
    /// Координата из поля настроек: пусто — null (нет запасной), число в [-max, max] — значение (точка или запятая).
    /// false — ввод неверный, прежнее значение не трогаем.
    /// </summary>
    public static bool TryParseCoord(string? text, double max, out double? value)
    {
        value = null;
        var t = (text ?? "").Trim();
        if (t.Length == 0) return true;
        t = t.Replace(',', '.');
        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return false;
        if (double.IsNaN(v) || Math.Abs(v) > max) return false;
        value = v;
        return true;
    }

    public static string FormatCoord(double? v) => v?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
}
