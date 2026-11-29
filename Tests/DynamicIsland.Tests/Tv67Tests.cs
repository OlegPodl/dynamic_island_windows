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
        Assert.Null(s.WeatherLatitude);
        Assert.Null(s.WeatherLongitude);
    }

    // --- Сервис: подставной HTTP, подставное место, кэш во временной папке ---

    private sealed class FakeHttp : HttpMessageHandler
    {
        public readonly List<Uri> Calls = new();
        public Func<HttpResponseMessage> Reply = () => new(HttpStatusCode.OK) { Content = new StringContent(Ok, Encoding.UTF8) };
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            lock (Calls) Calls.Add(r.RequestUri!);
            return Task.FromResult(Reply());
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

        s.SetFallback(59.93, 30.36);
        r.Now = r.Now.AddMinutes(30);
        await s.RefreshAsync();
        Assert.Contains("latitude=59.9&longitude=30.4&", Assert.Single(r.Http.Calls).Query);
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
