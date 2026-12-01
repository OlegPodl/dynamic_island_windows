using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv76Tests
{
    // Два Парижа: первый (крупнейший) — Франция, второй — Техас, США
    private const string Paris = """
    {"results":[
      {"name":"Париж","latitude":48.85341,"longitude":2.3488,"country_code":"FR","country":"Франция","admin1":"Иль-де-Франс"},
      {"name":"Париж","latitude":33.66094,"longitude":-95.55551,"country_code":"US","country":"США","admin1":"Техас"}
    ]}
    """;
    private const string Ok = """{"current":{"temperature_2m":5,"weather_code":3,"is_day":1}}""";

    [Theory]
    [InlineData("Париж", "Париж", null)]
    [InlineData("Париж, Франция", "Париж", "Франция")]
    [InlineData("Париж,техас", "Париж", "техас")]
    [InlineData("Париж, ", "Париж", null)]
    [InlineData("Париж, Техас, США", "Париж", "Техас, США")]
    public void SplitCity(string input, string name, string? q)
    {
        var (n, qq) = WeatherCodes.SplitCity(input);
        Assert.Equal(name, n);
        Assert.Equal(q, qq);
    }

    [Fact]
    public void GeocodeUri_Count()
    {
        Assert.Contains("count=1&", WeatherCodes.GeocodeUri("Париж").Query);
        Assert.Contains("count=10&", WeatherCodes.GeocodeUri("Париж", WeatherCodes.QualifiedCount).Query);
    }

    [Fact]
    public void Parse_NoQualifier_First()
    {
        var m = WeatherCodes.ParseGeocode(Paris, null)!.Value;
        Assert.Equal(new GeoPoint(48.9, 2.3), m.Point);
        Assert.Equal("Париж, Иль-де-Франс, Франция", m.Display);
    }

    [Theory]
    [InlineData("Техас")]   // регион
    [InlineData("США")]     // страна
    [InlineData("us")]      // код страны, регистр не важен
    [InlineData("Тех")]     // начало слова
    public void Parse_Qualifier_PicksMatching(string q)
    {
        var m = WeatherCodes.ParseGeocode(Paris, q)!.Value;
        Assert.Equal(new GeoPoint(33.7, -95.6), m.Point);
        Assert.Equal("Париж, Техас, США", m.Display);
    }

    [Fact]
    public void Parse_Qualifier_NoMatch_Null() => Assert.Null(WeatherCodes.ParseGeocode(Paris, "Германия"));

    [Fact]
    public void Parse_SkipsBadEntries()
    {
        const string json = """{"results":[{"name":"X","latitude":"bad","longitude":1},{"name":"Казань","latitude":55.79,"longitude":49.12,"country":"Россия","admin1":"Татарстан"}]}""";
        Assert.Equal(new GeoPoint(55.8, 49.1), WeatherCodes.ParseGeocode(json, null)!.Value.Point);
    }

    [Fact]
    public void Display_NoDuplicateRegion() =>
        Assert.Equal("Москва, Россия", WeatherCodes.Display("Москва", "Москва", "Россия"));

    [Theory]
    [InlineData(WeatherPlaceKind.CityNotFound, true)]
    [InlineData(WeatherPlaceKind.NoNetwork, true)]
    [InlineData(WeatherPlaceKind.LocationOff, true)]
    [InlineData(WeatherPlaceKind.City, false)]
    [InlineData(WeatherPlaceKind.Windows, false)]
    [InlineData(WeatherPlaceKind.Unknown, false)]
    public void Place_IsError(WeatherPlaceKind k, bool err) => Assert.Equal(err, new WeatherPlace(k).IsError);

    [Fact]
    public void Place_Text()
    {
        Assert.Equal("Париж, Франция", new WeatherPlace(WeatherPlaceKind.City, "Париж, Франция").Text);
        Assert.Equal("Город не найден", new WeatherPlace(WeatherPlaceKind.CityNotFound).Text);
        Assert.Equal("Нет сети", new WeatherPlace(WeatherPlaceKind.NoNetwork).Text);
        Assert.Contains("Местоположение выключено", new WeatherPlace(WeatherPlaceKind.LocationOff).Text);
    }

    // --- Сервис ---

    private sealed class Http : HttpMessageHandler
    {
        public readonly List<Uri> Calls = new();
        public Func<HttpResponseMessage> Geo = () => Json(Paris);
        public Func<HttpResponseMessage> Forecast = () => Json(Ok);
        public static HttpResponseMessage Json(string s) => new(HttpStatusCode.OK) { Content = new StringContent(s, Encoding.UTF8) };
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls.Add(r.RequestUri!);
            return Task.FromResult(r.RequestUri!.Host == WeatherCodes.GeoHost ? Geo() : Forecast());
        }
    }

    private sealed class Rig : IDisposable
    {
        public readonly string Dir = Path.Combine(Path.GetTempPath(), "tv76-" + Guid.NewGuid().ToString("N"));
        public readonly Http Http = new();
        public readonly List<WeatherPlace> Places = new();
        public GeoPoint? Windows;
        public DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        public WeatherService Make()
        {
            var s = new WeatherService(a => a(), Path.Combine(Dir, "weather.json"), _ => Task.FromResult(Windows), Http, () => Now, timer: false);
            s.PlaceChanged += Places.Add;
            return s;
        }
        public void Dispose() { try { Directory.Delete(Dir, true); } catch { } }
    }

    [Fact]
    public async Task Windows_Status()
    {
        using var r = new Rig { Windows = new GeoPoint(55.75, 37.62) };
        using var s = r.Make();
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Equal(new WeatherPlace(WeatherPlaceKind.Windows), s.Place);
        Assert.Equal(s.Place, r.Places[^1]);
    }

    [Fact]
    public async Task NoWindows_NoCity_LocationOff_NoNetworkCalls()
    {
        using var r = new Rig();
        using var s = r.Make();
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Equal(WeatherPlaceKind.LocationOff, s.Place.Kind);
        Assert.Empty(r.Http.Calls);
    }

    [Fact]
    public async Task City_WithCountry_PicksThatOne_SendsOnlyName()
    {
        using var r = new Rig();
        using var s = r.Make();
        s.SetCity("Париж, Техас");
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Equal(new WeatherPlace(WeatherPlaceKind.City, "Париж, Техас, США"), s.Place);
        var geo = r.Http.Calls.Find(u => u.Host == WeatherCodes.GeoHost)!;
        Assert.Contains("count=10&", geo.Query);
        Assert.DoesNotContain(Uri.EscapeDataString("Техас"), geo.Query); // уточнение наружу не уходит
        Assert.Contains(r.Http.Calls, u => u.Host == WeatherCodes.Host && u.Query.Contains("latitude=33.7&longitude=-95.6&"));
    }

    [Fact]
    public async Task City_NotFound_Status_NoForecast()
    {
        using var r = new Rig();
        r.Http.Geo = () => Http.Json("""{"generationtime_ms":0.3}""");
        using var s = r.Make();
        s.SetCity("Нетакогогорода");
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Equal(WeatherPlaceKind.CityNotFound, s.Place.Kind);
        Assert.DoesNotContain(r.Http.Calls, u => u.Host == WeatherCodes.Host);
    }

    [Fact]
    public async Task City_EmptyName_NotFound_NoNetwork()
    {
        using var r = new Rig();
        using var s = r.Make();
        s.SetCity(", Франция");
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Equal(WeatherPlaceKind.CityNotFound, s.Place.Kind);
        Assert.Empty(r.Http.Calls);
    }

    [Fact]
    public async Task City_QualifierMismatch_NotFound()
    {
        using var r = new Rig();
        using var s = r.Make();
        s.SetCity("Париж, Германия");
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Equal(WeatherPlaceKind.CityNotFound, s.Place.Kind);
    }

    [Fact]
    public async Task Offline_NoNetwork_ThenRecovers()
    {
        using var r = new Rig();
        r.Http.Geo = () => throw new HttpRequestException("offline");
        using var s = r.Make();
        s.SetCity("Париж");
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Equal(WeatherPlaceKind.NoNetwork, s.Place.Kind);

        r.Http.Geo = () => Http.Json(Paris);
        r.Now = r.Now.AddMinutes(30);
        await s.RefreshAsync();
        Assert.Equal(new WeatherPlace(WeatherPlaceKind.City, "Париж, Иль-де-Франс, Франция"), s.Place);
    }

    [Fact]
    public async Task WindowsPlace_ForecastOffline_NoNetwork()
    {
        using var r = new Rig { Windows = new GeoPoint(55.75, 37.62) };
        r.Http.Forecast = () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        using var s = r.Make();
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Equal(WeatherPlaceKind.NoNetwork, s.Place.Kind);
    }

    [Fact]
    public async Task FoundName_Cached_ShownOnRestart_WithoutNetwork()
    {
        using var r = new Rig();
        using (var s = r.Make()) { s.SetCity("Париж, США"); s.SetEnabled(true); await s.RefreshAsync(); }
        int calls = r.Http.Calls.Count;
        using var s2 = r.Make();
        s2.SetCity("Париж, США");
        s2.SetEnabled(true); // статус из кэша сразу
        Assert.Equal(new WeatherPlace(WeatherPlaceKind.City, "Париж, Техас, США"), s2.Place);
        Assert.Equal(calls, r.Http.Calls.Count);
    }

    [Fact]
    public async Task StatusEvent_OnlyOnChange_AndUnknownWhenDisabled()
    {
        using var r = new Rig();
        using var s = r.Make();
        s.SetCity("Париж");
        s.SetEnabled(true);
        await s.RefreshAsync();
        r.Now = r.Now.AddMinutes(30);
        await s.RefreshAsync();
        Assert.Single(r.Places); // тот же статус второй раз не шлём
        s.SetEnabled(false);
        Assert.Equal(WeatherPlaceKind.Unknown, r.Places[^1].Kind);
    }

    // --- TV-79: после перезапуска со свежим кэшем строка статуса места не пустая ---

    [Fact]
    public async Task Tv79_Restart_EmptyCity_FreshCache_LocationOffAtOnce()
    {
        using var r = new Rig();
        using (var s = r.Make()) { s.SetCity("Париж"); s.SetEnabled(true); await s.RefreshAsync(); } // свежий weather.json
        using var s2 = r.Make();
        s2.SetCity("");
        s2.SetEnabled(true); // цикл отложен до 30 мин — статус должен прийти сразу
        Assert.True(s2.FirstRefreshDue > TimeSpan.Zero);
        Assert.Equal(WeatherPlaceKind.LocationOff, s2.Place.Kind);
        Assert.Equal(WeatherPlaceKind.LocationOff, r.Places[^1].Kind);
    }

    [Fact]
    public async Task Tv79_Restart_NewCityNotInCache_SearchesAtOnce()
    {
        using var r = new Rig();
        using (var s = r.Make()) { s.SetCity("Париж"); s.SetEnabled(true); await s.RefreshAsync(); }
        using var s2 = r.Make();
        s2.SetCity("Москва"); // в кэше Париж — искать сразу, а не через 30 мин
        s2.SetEnabled(true);
        Assert.Equal(TimeSpan.Zero, s2.FirstRefreshDue);
    }

    [Fact]
    public async Task Tv79_Restart_SameCity_FreshCache_WaitsAsBefore()
    {
        using var r = new Rig();
        using (var s = r.Make()) { s.SetCity("Париж"); s.SetEnabled(true); await s.RefreshAsync(); }
        using var s2 = r.Make();
        s2.SetCity("Париж");
        s2.SetEnabled(true);
        Assert.True(s2.FirstRefreshDue > TimeSpan.Zero); // кэш свежий — сеть не дёргаем
        Assert.Equal(WeatherPlaceKind.City, s2.Place.Kind);
    }
}
