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

public class Tv67Tests
{
    private const string Ok = """{"latitude":55.75,"current":{"time":"2026-11-29T21:00","interval":900,"temperature_2m":-3.4,"weather_code":71,"is_day":0}}""";

    [Fact]
    public void Uri_OnlyOpenMeteo_RoundedInvariant()
    {
        var p = GeoPoint.Rounded(55.7558, 37.6173)!.Value;
        var u = WeatherCodes.ForecastUri(p);
        Assert.Equal("https", u.Scheme);
        Assert.Equal("api.open-meteo.com", u.Host);
        Assert.Contains("latitude=55.8&longitude=37.6&", u.Query); // 0.1°, точка, а не запятая
    }

    [Theory]
    [InlineData(-33.86, 151.21, -33.9, 151.2)]
    [InlineData(0.05, -0.05, 0.1, -0.1)]
    public void Rounded_To01(double lat, double lon, double elat, double elon) =>
        Assert.Equal(new GeoPoint(elat, elon), GeoPoint.Rounded(lat, lon));

    [Theory]
    [InlineData(91, 0)]
    [InlineData(0, 181)]
    [InlineData(double.NaN, 0)]
    public void Rounded_RejectsGarbage(double lat, double lon) => Assert.Null(GeoPoint.Rounded(lat, lon));

    [Fact]
    public void Parse_Current()
    {
        var at = new DateTime(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc);
        var w = WeatherCodes.Parse(Ok, at)!.Value;
        Assert.Equal(-3.4, w.TempC);
        Assert.Equal(71, w.Code);
        Assert.False(w.IsDay);
        Assert.Equal(at, w.FetchedUtc);
        Assert.Equal(WeatherKind.Snow, w.Kind);
        Assert.Equal("Снег", w.Text);
        Assert.Equal("−3°", w.TempText);
    }

    [Fact]
    public void Parse_FractionalIsDay_DoesNotThrow()
    {
        var w = WeatherCodes.Parse("""{"current":{"temperature_2m":1,"weather_code":0,"is_day":0.0}}""", DateTime.UtcNow);
        Assert.False(w!.Value.IsDay);
        Assert.True(WeatherCodes.Parse("""{"current":{"temperature_2m":1,"weather_code":0,"is_day":1.0}}""", DateTime.UtcNow)!.Value.IsDay);
    }

    [Fact]
    public void Http_NoRedirects() => Assert.False(WeatherService.CreateHandler().AllowAutoRedirect);

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{"current":{"weather_code":1}}""")]
    [InlineData("""{"current":{"temperature_2m":"x","weather_code":1}}""")]
    [InlineData("""{"current":{"temperature_2m":500,"weather_code":1}}""")]
    [InlineData("""{"error":true,"reason":"bad"}""")]
    public void Parse_Garbage_Null(string json) => Assert.Null(WeatherCodes.Parse(json, DateTime.UtcNow));

    [Theory]
    [InlineData(0, WeatherKind.Clear)]
    [InlineData(2, WeatherKind.PartlyCloudy)]
    [InlineData(3, WeatherKind.Cloudy)]
    [InlineData(45, WeatherKind.Fog)]
    [InlineData(53, WeatherKind.Drizzle)]
    [InlineData(81, WeatherKind.Rain)]
    [InlineData(86, WeatherKind.Snow)]
    [InlineData(99, WeatherKind.Thunder)]
    [InlineData(42, WeatherKind.Unknown)]
    public void Kind_FromWmo(int code, WeatherKind k) => Assert.Equal(k, WeatherCodes.Kind(code));

    [Theory]
    [InlineData(12.4, "+12°")]
    [InlineData(0.4, "0°")]
    [InlineData(-0.4, "0°")]
    [InlineData(-2.5, "−3°")]
    public void Temp_Text(double c, string s) => Assert.Equal(s, WeatherCodes.FormatTemp(c));

    [Fact]
    public void Location_OncePerDay()
    {
        var now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(WeatherCodes.NeedsLocation(null, now));
        Assert.False(WeatherCodes.NeedsLocation(now.AddHours(-23), now));
        Assert.True(WeatherCodes.NeedsLocation(now.AddHours(-24), now));
    }

    [Fact]
    public void Settings_Defaults()
    {
        var s = new AppSettings();
        Assert.True(s.WeatherEnabled);
        Assert.Null(s.WeatherCity);
    }

    private const string Geo = """{"results":[{"name":"Санкт-Петербург","latitude":59.93863,"longitude":30.31413}]}""";

    [Fact]
    public void GeocodeUri_OnlyGeoHost_CityEscaped()
    {
        var u = WeatherCodes.GeocodeUri("Санкт-Петербург&count=99#x");
        Assert.Equal("https", u.Scheme);
        Assert.Equal("geocoding-api.open-meteo.com", u.Host);
        Assert.Contains("count=1&", u.Query);
        Assert.DoesNotContain("count=99", u.Query); // город не вылезает в соседние параметры
        Assert.Equal("", u.Fragment);
    }

    [Theory]
    [InlineData("  Москва ", "Москва")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    [InlineData("Мос\nква", null)]
    public void NormalizeCity(string? input, string? expected) => Assert.Equal(expected, WeatherCodes.NormalizeCity(input));

    [Fact]
    public void NormalizeCity_TooLong_Null() => Assert.Null(WeatherCodes.NormalizeCity(new string('а', 101)));

    [Fact]
    public void ParseGeocode_FirstResult_Rounded() =>
        Assert.Equal(new GeoPoint(59.9, 30.3), WeatherCodes.ParseGeocode(Geo));

    [Theory]
    [InlineData("""{"generationtime_ms":0.5}""")]      // город не найден — results нет
    [InlineData("""{"results":[]}""")]
    [InlineData("""{"results":[{"latitude":"x","longitude":1}]}""")]
    [InlineData("""{"results":[{"latitude":95,"longitude":1}]}""")]
    [InlineData("""{"results":{"latitude":1}}""")]
    [InlineData("""[1,2]""")]
    [InlineData("not json")]
    public void ParseGeocode_Garbage_Null(string json) => Assert.Null(WeatherCodes.ParseGeocode(json));

    [Theory]
    [InlineData("""{"current":{"temperature_2m":1,"weather_code":0,"is_day":true}}""")]
    [InlineData("""{"current":{"temperature_2m":1,"weather_code":0,"is_day":"1"}}""")]
    public void Parse_NonNumericIsDay_DoesNotThrow(string json) => Assert.NotNull(WeatherCodes.Parse(json, DateTime.UtcNow));

    [Fact]
    public void Parse_RootArray_Null() => Assert.Null(WeatherCodes.Parse("[1]", DateTime.UtcNow));

    // --- Сервис: подставной HTTP, подставное место, кэш во временной папке ---

    private sealed class FakeHttp : HttpMessageHandler
    {
        public readonly List<Uri> Calls = new();
        public Func<HttpResponseMessage> Reply = () => new(HttpStatusCode.OK) { Content = new StringContent(Ok, Encoding.UTF8) };
        public Func<HttpResponseMessage> GeoReply = () => new(HttpStatusCode.OK) { Content = new StringContent(Geo, Encoding.UTF8) };
        public int GeoCalls => Calls.FindAll(u => u.Host == WeatherCodes.GeoHost).Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            lock (Calls) Calls.Add(r.RequestUri!);
            return Task.FromResult(r.RequestUri!.Host == WeatherCodes.GeoHost ? GeoReply() : Reply());
        }
    }

    private sealed class Rig : IDisposable
    {
        public readonly string Dir = Path.Combine(Path.GetTempPath(), "tv67-" + Guid.NewGuid().ToString("N"));
        public readonly FakeHttp Http = new();
        public readonly List<WeatherNow?> Events = new();
        public DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        public GeoPoint? Place = new GeoPoint(55.7558, 37.6173);
        public int LocationCalls;
        public string Cache => Path.Combine(Dir, "weather.json");

        public WeatherService Make(bool withLocation = true) =>
            Wire(new WeatherService(a => a(), Cache,
                withLocation ? ct => { LocationCalls++; return Task.FromResult(Place); } : null,
                Http, () => Now, timer: false));

        private WeatherService Wire(WeatherService s) { s.Updated += Events.Add; return s; }
        public void Dispose() { try { Directory.Delete(Dir, true); } catch { } }
    }

    [Fact]
    public async Task Refresh_UsesWindowsPlace_Rounded_AndPublishes()
    {
        using var r = new Rig();
        using var s = r.Make();
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Contains(r.Http.Calls, u => u.Query.Contains("latitude=55.8&longitude=37.6&"));
        Assert.Equal(-3.4, s.Current!.Value.TempC);
        Assert.Equal(-3.4, r.Events[^1]!.Value.TempC);
        Assert.DoesNotContain("55.7558", File.ReadAllText(r.Cache)); // точные координаты на диск не попадают
    }

    [Fact]
    public async Task Location_AskedOncePerDay_NotEveryRefresh()
    {
        using var r = new Rig();
        using var s = r.Make();
        s.SetEnabled(true);
        await s.RefreshAsync();
        r.Now = r.Now.AddMinutes(30);
        await s.RefreshAsync();
        Assert.Equal(1, r.LocationCalls);
        r.Now = r.Now.AddHours(24);
        await s.RefreshAsync();
        Assert.Equal(2, r.LocationCalls);
    }

    [Fact]
    public async Task NoWindowsPlace_FallsBackToSettings_ElseSilent()
    {
        using var r = new Rig { Place = null };
        using var s = r.Make();
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Empty(r.Http.Calls); // ни места, ни запасного — в сеть не ходим
        Assert.Null(s.Current);

        s.SetCity("Санкт-Петербург");
        r.Now = r.Now.AddMinutes(30);
        await s.RefreshAsync();
        Assert.Equal(2, r.Http.Calls.Count);
        Assert.Equal(WeatherCodes.GeoHost, r.Http.Calls[0].Host);              // сначала город → координаты
        Assert.Contains("latitude=59.9&longitude=30.3&", r.Http.Calls[1].Query); // потом погода по ним
        Assert.NotNull(s.Current);
    }

    [Fact]
    public async Task City_GeocodedOnce_UntilCityChanges_AndSurvivesRestart()
    {
        using var r = new Rig { Place = null };
        using (var s = r.Make())
        {
            s.SetCity("Санкт-Петербург");
            s.SetEnabled(true);
            await s.RefreshAsync();
            r.Now = r.Now.AddMinutes(30);
            await s.RefreshAsync();
            s.SetCity("  санкт-петербург "); // тот же город — не геокодим
            r.Now = r.Now.AddMinutes(30);
            await s.RefreshAsync();
            Assert.Equal(1, r.Http.GeoCalls);
        }
        using (var s2 = r.Make()) // перезапуск: координаты города из кэша
        {
            s2.SetCity("Санкт-Петербург");
            s2.SetEnabled(true);
            r.Now = r.Now.AddHours(1);
            await s2.RefreshAsync();
            Assert.Equal(1, r.Http.GeoCalls);

            s2.SetCity("Казань");
            await s2.RefreshAsync();
            Assert.Equal(2, r.Http.GeoCalls);
            Assert.Contains("name=%D0%9A%D0%B0%D0%B7%D0%B0%D0%BD%D1%8C", r.Http.Calls.FindLast(u => u.Host == WeatherCodes.GeoHost)!.Query);
        }
    }

    [Fact]
    public async Task City_WindowsPlaceWins_NoGeocode()
    {
        using var r = new Rig();
        using var s = r.Make();
        s.SetCity("Казань");
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Equal(0, r.Http.GeoCalls);
        Assert.Contains(r.Http.Calls, u => u.Query.Contains("latitude=55.8&longitude=37.6&"));
    }

    [Fact]
    public async Task City_NotFoundOrOffline_Silent_RetriedNextCycle()
    {
        using var r = new Rig { Place = null };
        r.Http.GeoReply = () => throw new HttpRequestException("offline");
        using var s = r.Make();
        s.SetCity("Казань");
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Null(s.Current);
        Assert.Equal(1, r.Http.Calls.Count); // погоду без координат не просим

        r.Http.GeoReply = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Geo) };
        r.Now = r.Now.AddMinutes(30);
        await s.RefreshAsync();
        Assert.Equal(2, r.Http.GeoCalls);
        Assert.NotNull(s.Current);
    }

    [Fact]
    public async Task Offline_KeepsLastUntilStale_ThenHides()
    {
        using var r = new Rig();
        using var s = r.Make();
        s.SetEnabled(true);
        await s.RefreshAsync();
        r.Http.Reply = () => throw new HttpRequestException("offline");
        r.Now = r.Now.AddHours(1);
        await s.RefreshAsync();
        Assert.NotNull(s.Current); // час без сети — показываем прошлую
        r.Now = r.Now.AddHours(3);
        await s.RefreshAsync();
        Assert.Null(s.Current);
        Assert.Null(r.Events[^1]); // UI получил «спрятать»
    }

    [Fact]
    public async Task ServerError_Silent()
    {
        using var r = new Rig();
        r.Http.Reply = () => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        using var s = r.Make();
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Null(s.Current);
        Assert.Empty(r.Events);
    }

    [Fact]
    public async Task TooLargeResponse_Ignored()
    {
        using var r = new Rig();
        r.Http.Reply = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string(' ', 70_000) + Ok) };
        using var s = r.Make();
        s.SetEnabled(true);
        await s.RefreshAsync();
        Assert.Null(s.Current);
    }

    [Fact]
    public async Task Restart_FreshCache_NoNetwork()
    {
        using var r = new Rig();
        using (var s1 = r.Make()) { s1.SetEnabled(true); await s1.RefreshAsync(); }
        int calls = r.Http.Calls.Count;
        r.Now = r.Now.AddMinutes(10);
        using var s2 = r.Make();
        s2.SetEnabled(true); // кэш 10 мин — показываем сразу, таймер на оставшиеся 20 мин
        Assert.Equal(-3.4, s2.Current!.Value.TempC);
        Assert.Equal(calls, r.Http.Calls.Count);
    }

    [Fact]
    public async Task Disabled_NoRequests_AndHides()
    {
        using var r = new Rig();
        using var s = r.Make();
        await s.RefreshAsync(); // не включён — ничего
        Assert.Empty(r.Http.Calls);
        s.SetEnabled(true);
        await s.RefreshAsync();
        s.SetEnabled(false);
        Assert.Null(s.Current);
        Assert.Null(r.Events[^1]);
        await s.RefreshAsync();
        Assert.Single(r.Http.Calls);
    }
}

public class Tv67BenchTests
{
    [Fact]
    public void BenchCache_SeparateFromOwner_NextToBenchSettings()
    {
        var owner = WeatherService.CachePathFor(bench: false);
        var bench = WeatherService.CachePathFor(bench: true);
        Assert.NotEqual(owner, bench, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(System.IO.Path.GetDirectoryName(AppSettings.PathFor(bench: true)), System.IO.Path.GetDirectoryName(bench));
        Assert.EndsWith(System.IO.Path.Combine("DynamicIsland", "weather.json"), owner);
        Assert.StartsWith(System.IO.Path.GetTempPath(), bench, StringComparison.OrdinalIgnoreCase);
    }
}
