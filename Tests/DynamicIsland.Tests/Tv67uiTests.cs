using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-67ui: погода в свёрнутой пилюле и хабе, галочка и запасные координаты в настройках.</summary>
public class Tv67uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void Glyph_EveryKindHasOne_DayNightDiffersForClear()
    {
        foreach (WeatherKind k in Enum.GetValues(typeof(WeatherKind)))
            Assert.False(string.IsNullOrEmpty(WeatherView.Glyph(k, true)));
        Assert.NotEqual(WeatherView.Glyph(WeatherKind.Clear, true), WeatherView.Glyph(WeatherKind.Clear, false));
        Assert.NotEqual(WeatherView.Glyph(WeatherKind.Rain, true), WeatherView.Glyph(WeatherKind.Snow, true));
    }

    [Fact]
    public void Describe_TextAndTemp()
    {
        var w = new WeatherNow(12.4, 3, true, DateTime.UtcNow);
        Assert.Equal($"{w.Text}, {w.TempText}", WeatherView.Describe(w));
    }

    [Theory]
    [InlineData("", 90, true, null)]
    [InlineData("  ", 90, true, null)]
    [InlineData("55.75", 90, true, 55.75)]
    [InlineData("55,75", 90, true, 55.75)]
    [InlineData("-37.8", 90, true, -37.8)]
    [InlineData("90", 90, true, 90.0)]
    [InlineData("91", 90, false, null)]
    [InlineData("-181", 180, false, null)]
    [InlineData("abc", 90, false, null)]
    [InlineData("NaN", 90, false, null)]
    public void TryParseCoord(string text, double max, bool ok, double? expected)
    {
        Assert.Equal(ok, WeatherView.TryParseCoord(text, max, out var v));
        Assert.Equal(expected, v);
    }

    [Fact]
    public void FormatCoord_RoundTrips()
    {
        Assert.Equal("", WeatherView.FormatCoord(null));
        Assert.Equal("55.75", WeatherView.FormatCoord(55.75));
        Assert.True(WeatherView.TryParseCoord(WeatherView.FormatCoord(-0.1), 90, out var v));
        Assert.Equal(-0.1, v);
    }

    [Fact]
    public void Compact_WiderOnlyWhileShown_NotInMediaLayer()
    {
        var w = Src("UI", "IslandWindow.Weather.cs");
        Assert.Contains("_weatherShown ? new Size(CompactSize.Width + WeatherView.CompactExtraWidth, CompactSize.Height) : CompactSize", w);
        Assert.Contains("if (_state == IslandState.Compact && !IsMusicPlaying) GoCompact();", w);
        Assert.DoesNotContain("Timer", w);
        Assert.Contains("AnimateTo(CompactSizeNow());", Src("UI", "IslandWindow.xaml.cs"));

        var x = Src("UI", "IslandWindow.xaml");
        int compact = x.IndexOf("x:Name=\"CompactLayer\"", StringComparison.Ordinal);
        int media = x.IndexOf("x:Name=\"CompactMediaLayer\"", StringComparison.Ordinal);
        int hub = x.IndexOf("x:Name=\"HubLayer\"", StringComparison.Ordinal);
        int cw = x.IndexOf("x:Name=\"CompactWeather\"", StringComparison.Ordinal);
        Assert.True(compact < cw && cw < media, "погода только в обычном свёрнутом виде");
        Assert.True(x.IndexOf("x:Name=\"HubWeather\"", StringComparison.Ordinal) > hub);
    }

    [Fact]
    public void Hidden_WhenServiceSaysNull()
    {
        var w = Src("UI", "IslandWindow.Weather.cs");
        Assert.Contains("bool show = w != null;", w);
        Assert.Contains("CompactWeather.Visibility = v;", w);
        Assert.Contains("HubWeather.Visibility = v;", w);
        Assert.Contains("weather.Updated += OnWeatherUpdated;", w);
        Assert.Contains("_weather.Updated -= OnWeatherUpdated;", w);
        Assert.Contains("DetachWeather();", Src("UI", "IslandWindow.xaml.cs"));
    }

    [Fact]
    public void App_CreatesWithWindowsLocation_FallbackBeforeEnable_Disposes()
    {
        var a = Src("App.xaml.cs");
        int create = a.IndexOf("_weather = new WeatherService(a => Dispatcher.BeginInvoke(a), location: WindowsLocation.GetAsync);", StringComparison.Ordinal);
        int attach = a.IndexOf("_island.AttachWeather(_weather);", StringComparison.Ordinal);
        int fallback = a.IndexOf("_weather.SetFallback(Settings.WeatherLatitude, Settings.WeatherLongitude);", StringComparison.Ordinal);
        int enable = a.IndexOf("_weather.SetEnabled(Settings.WeatherEnabled);", StringComparison.Ordinal);
        Assert.True(create > 0 && attach > create && fallback > attach && enable > fallback);
        Assert.Contains("_weather?.Dispose();", a);
    }

    [Fact]
    public void Settings_ToggleAndCoordsApplyLive()
    {
        var c = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("((App)Application.Current).Weather?.SetEnabled(_settings.WeatherEnabled)", c);
        Assert.Contains("WeatherView.TryParseCoord(WeatherLatBox.Text, 90, out var lat)", c);
        Assert.Contains("WeatherView.TryParseCoord(WeatherLonBox.Text, 180, out var lon)", c);
        Assert.Contains("((App)Application.Current).Weather?.SetFallback(_settings.WeatherLatitude, _settings.WeatherLongitude)", c);
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("Checked=\"Weather_Changed\" Unchecked=\"Weather_Changed\"", x);
        Assert.Equal(2, x.Split("LostFocus=\"WeatherCoord_LostFocus\"").Length - 1);
    }
}
