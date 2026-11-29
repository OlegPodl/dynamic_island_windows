using System;
using System.Globalization;
using System.Text.Json;

namespace DynamicIsland.Core;

/// <summary>Вид значка погоды (TV-67) — UI сам рисует по нему иконку.</summary>
public enum WeatherKind { Unknown, Clear, PartlyCloudy, Cloudy, Fog, Drizzle, Rain, Snow, Thunder }

/// <summary>Текущая погода: температура °C, код WMO, день/ночь, когда получена (UTC).</summary>
public readonly record struct WeatherNow(double TempC, int Code, bool IsDay, DateTime FetchedUtc)
{
    public WeatherKind Kind => WeatherCodes.Kind(Code);
    public string Text => WeatherCodes.Text(Code);
    /// <summary>«−3°», «+12°», «0°» — целые градусы, минус типографский.</summary>
    public string TempText => WeatherCodes.FormatTemp(TempC);
}

/// <summary>Координаты, уже округлённые до 0.1° (~10 км) — точнее наружу не уходят.</summary>
public readonly record struct GeoPoint(double Lat, double Lon)
{
    public static GeoPoint? Rounded(double lat, double lon)
    {
        if (double.IsNaN(lat) || double.IsNaN(lon) || lat is < -90 or > 90 || lon is < -180 or > 180) return null;
        return new GeoPoint(Math.Round(lat, 1, MidpointRounding.AwayFromZero), Math.Round(lon, 1, MidpointRounding.AwayFromZero));
    }
}

/// <summary>Находка геокодера: точка (уже округлена) и имя для показа «Париж, Иль-де-Франс, Франция».</summary>
public readonly record struct GeoMatch(GeoPoint Point, string Display);

/// <summary>Откуда погода / что не так с местом (TV-76) — для строки под полем «Город».</summary>
public enum WeatherPlaceKind
{
    /// <summary>Ещё не знаем (не включено / первый цикл не прошёл).</summary>
    Unknown,
    /// <summary>Место дала Windows.</summary>
    Windows,
    /// <summary>Город из настроек найден; Display — «Париж, Франция».</summary>
    City,
    /// <summary>Геокодер ответил, но такого города (с таким уточнением) нет.</summary>
    CityNotFound,
    /// <summary>Нет сети / сервис не ответил.</summary>
    NoNetwork,
    /// <summary>Windows место не дала, а город не задан.</summary>
    LocationOff,
}

/// <summary>Статус места погоды (TV-76); Display — найденное имя города (только для City).</summary>
public readonly record struct WeatherPlace(WeatherPlaceKind Kind, string? Display = null)
{
    /// <summary>Ошибка, которую стоит показать под полем «Город».</summary>
    public bool IsError => Kind is WeatherPlaceKind.CityNotFound or WeatherPlaceKind.NoNetwork or WeatherPlaceKind.LocationOff;

    /// <summary>Готовый текст для строки под полем (UI может свой).</summary>
    public string Text => Kind switch
    {
        WeatherPlaceKind.Windows => "Место определяет Windows",
        WeatherPlaceKind.City => Display ?? "",
        WeatherPlaceKind.CityNotFound => "Город не найден",
        WeatherPlaceKind.NoNetwork => "Нет сети",
        WeatherPlaceKind.LocationOff => "Местоположение выключено — укажите город",
        _ => "",
    };
}

/// <summary>Чистые правила погоды Open-Meteo (TV-67). Покрыто тестами.</summary>
public static class WeatherCodes
{
    public const string Host = "api.open-meteo.com";

    /// <summary>Сколько ждём между запросами погоды.</summary>
    public static readonly TimeSpan Refresh = TimeSpan.FromMinutes(30);
    /// <summary>Место из Windows спрашиваем не чаще раза в сутки.</summary>
    public static readonly TimeSpan LocationMaxAge = TimeSpan.FromHours(24);
    /// <summary>Старше этого погоду не показываем (сеть пропала надолго — тихо молчим).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(3);
    /// <summary>Ответ больше — не читаем.</summary>
    public const int MaxResponseBytes = 64 * 1024;

    /// <summary>Единственный адрес, куда ходим: только api.open-meteo.com, только округлённые координаты.</summary>
    public static Uri ForecastUri(GeoPoint p) => new(string.Create(CultureInfo.InvariantCulture,
        $"https://{Host}/v1/forecast?latitude={p.Lat:0.0}&longitude={p.Lon:0.0}&current=temperature_2m,weather_code,is_day&timezone=auto"));

    /// <summary>Геокодер Open-Meteo: город словом → координаты. Второй и последний хост, куда ходим.</summary>
    public const string GeoHost = "geocoding-api.open-meteo.com";
    public const int MaxCityLength = 100;

    /// <summary>Город из настроек: обрезка пробелов; пусто, длиннее 100 или с управляющими символами — null.</summary>
    public static string? NormalizeCity(string? city)
    {
        var c = city?.Trim();
        if (string.IsNullOrEmpty(c) || c.Length > MaxCityLength) return null;
        foreach (var ch in c) if (char.IsControl(ch)) return null;
        return c;
    }

    /// <summary>Сколько находок просим, когда город уточнён страной/регионом (одноимённые города).</summary>
    public const int QualifiedCount = 10;

    /// <summary>
    /// «Париж, Франция» → имя «Париж» и уточнение «Франция» (страна, код страны или регион); без запятой — уточнения нет.
    /// В геокодер уходит только имя; уточнение фильтрует находки у нас.
    /// </summary>
    public static (string Name, string? Qualifier) SplitCity(string city)
    {
        int comma = city.IndexOf(',');
        if (comma < 0) return (city.Trim(), null);
        var name = city[..comma].Trim();
        var q = city[(comma + 1)..].Trim().TrimEnd(',').Trim();
        return (name, q.Length > 0 ? q : null);
    }

    /// <summary>Запрос геокодера: только GeoHost, имя экранировано целиком (в query ничего не подмешать).</summary>
    public static Uri GeocodeUri(string name, int count = 1) =>
        new(string.Create(CultureInfo.InvariantCulture,
            $"https://{GeoHost}/v1/search?name={Uri.EscapeDataString(name)}&count={count}&language=ru&format=json"));

    /// <summary>Разбор ответа геокодера: первая находка, координаты округлены до 0.1°; нет/мусор — null.</summary>
    public static GeoPoint? ParseGeocode(string json) => ParseGeocode(json, null)?.Point;

    /// <summary>
    /// Находка геокодера под уточнение: без уточнения — первая (самая крупная); с уточнением — первая, у которой страна,
    /// код страны или регион (admin1) совпадает с ним или начинается с него (без учёта регистра). Нет/мусор — null.
    /// </summary>
    public static GeoMatch? ParseGeocode(string json, string? qualifier)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("results", out var res) || res.ValueKind != JsonValueKind.Array) return null;
            foreach (var r in res.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.Object) continue;
                if (!r.TryGetProperty("latitude", out var la) || la.ValueKind != JsonValueKind.Number) continue;
                if (!r.TryGetProperty("longitude", out var lo) || lo.ValueKind != JsonValueKind.Number) continue;
                string? name = Str(r, "name"), country = Str(r, "country"), code = Str(r, "country_code"), admin = Str(r, "admin1");
                if (qualifier != null && !Matches(qualifier, country) && !Matches(qualifier, code) && !Matches(qualifier, admin)) continue;
                if (GeoPoint.Rounded(la.GetDouble(), lo.GetDouble()) is not GeoPoint p) continue;
                return new GeoMatch(p, Display(name, admin, country));
            }
            return null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; } // мусор вместо ожидаемых типов
    }

    private static string? Str(JsonElement o, string prop)
    {
        if (!o.TryGetProperty(prop, out var v) || v.ValueKind != JsonValueKind.String) return null;
        var s = v.GetString()?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length > MaxCityLength) return null;
        foreach (var ch in s) if (char.IsControl(ch)) return null;
        return s;
    }

    private static bool Matches(string qualifier, string? field) =>
        field != null && field.StartsWith(qualifier, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>«Париж, Франция»; регион добавляем, только если он не повторяет имя («Москва, Россия», а не «Москва, Москва, Россия»).</summary>
    internal static string Display(string? name, string? admin1, string? country)
    {
        var parts = new System.Collections.Generic.List<string>();
        if (name != null) parts.Add(name);
        if (admin1 != null && !string.Equals(admin1, name, StringComparison.CurrentCultureIgnoreCase)) parts.Add(admin1);
        if (country != null) parts.Add(country);
        return parts.Count > 0 ? string.Join(", ", parts) : "?";
    }

    /// <summary>Разбор ответа Open-Meteo; что-то не так — null.</summary>
    public static WeatherNow? Parse(string json, DateTime fetchedUtc)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("current", out var cur)) return null;
            if (!cur.TryGetProperty("temperature_2m", out var t) || t.ValueKind != JsonValueKind.Number) return null;
            if (!cur.TryGetProperty("weather_code", out var c) || !c.TryGetInt32(out var code)) return null;
            bool day = !cur.TryGetProperty("is_day", out var d) || d.ValueKind != JsonValueKind.Number || !d.TryGetDouble(out var dd) || dd != 0;
            var temp = t.GetDouble();
            if (double.IsNaN(temp) || temp is < -100 or > 100) return null;
            return new WeatherNow(temp, code, day, fetchedUtc);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; } // мусор вместо ожидаемых типов
    }

    public static bool IsStale(WeatherNow w, DateTime nowUtc) => nowUtc - w.FetchedUtc > StaleAfter;

    public static bool NeedsLocation(DateTime? locatedUtc, DateTime nowUtc) =>
        locatedUtc == null || nowUtc - locatedUtc.Value >= LocationMaxAge;

    public static WeatherKind Kind(int code) => code switch
    {
        0 => WeatherKind.Clear,
        1 or 2 => WeatherKind.PartlyCloudy,
        3 => WeatherKind.Cloudy,
        45 or 48 => WeatherKind.Fog,
        51 or 53 or 55 or 56 or 57 => WeatherKind.Drizzle,
        61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => WeatherKind.Rain,
        71 or 73 or 75 or 77 or 85 or 86 => WeatherKind.Snow,
        95 or 96 or 99 => WeatherKind.Thunder,
        _ => WeatherKind.Unknown,
    };

    public static string Text(int code) => code switch
    {
        0 => "Ясно",
        1 => "Малооблачно",
        2 => "Переменная облачность",
        3 => "Пасмурно",
        45 or 48 => "Туман",
        51 or 53 or 55 => "Морось",
        56 or 57 => "Ледяная морось",
        61 or 63 or 65 => "Дождь",
        66 or 67 => "Ледяной дождь",
        71 or 73 or 75 => "Снег",
        77 => "Снежная крупа",
        80 or 81 or 82 => "Ливень",
        85 or 86 => "Снегопад",
        95 => "Гроза",
        96 or 99 => "Гроза с градом",
        _ => "",
    };

    public static string FormatTemp(double c)
    {
        var r = (int)Math.Round(c, MidpointRounding.AwayFromZero);
        return r switch { > 0 => "+" + r + "°", < 0 => "−" + (-r) + "°", _ => "0°" };
    }
}
