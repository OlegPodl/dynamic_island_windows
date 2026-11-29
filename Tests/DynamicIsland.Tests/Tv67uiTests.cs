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
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  Москва ", "Москва")]
    [InlineData("Saint Petersburg", "Saint Petersburg")]
    public void CleanCity(string? text, string? expected) => Assert.Equal(expected, WeatherView.CleanCity(text));

    [Fact]
    public void CleanCity_CapsLength()
    {
        Assert.Equal(60, WeatherView.CleanCity(new string('я', 200))!.Length);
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
    public void App_CreatesWithWindowsLocation_CityBeforeEnable_Disposes()
    {
        var a = Src("App.xaml.cs");
        int create = a.IndexOf("_weather = new WeatherService(a => Dispatcher.BeginInvoke(a), location: WindowsLocation.GetAsync);", StringComparison.Ordinal);
        int attach = a.IndexOf("_island.AttachWeather(_weather);", StringComparison.Ordinal);
        int fallback = a.IndexOf("_weather.SetCity(Settings.WeatherCity);", StringComparison.Ordinal);
        int enable = a.IndexOf("_weather.SetEnabled(Settings.WeatherEnabled);", StringComparison.Ordinal);
        Assert.True(create > 0 && attach > create && fallback > attach && enable > fallback);
        Assert.Contains("_weather?.Dispose();", a);
    }

    [Fact]
    public void Settings_ToggleAndCityApplyLive_NoCoords()
    {
        var c = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("((App)Application.Current).Weather?.SetEnabled(_settings.WeatherEnabled)", c);
        Assert.Contains("_settings.WeatherCity = WeatherView.CleanCity(WeatherCityBox.Text);", c);
        Assert.Contains("((App)Application.Current).Weather?.SetCity(_settings.WeatherCity)", c);
        Assert.DoesNotContain("Latitude", c);
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("Checked=\"Weather_Changed\" Unchecked=\"Weather_Changed\"", x);
        Assert.Contains("x:Name=\"WeatherCityBox\"", x);
        Assert.Contains("LostFocus=\"WeatherCity_LostFocus\"", x); // не на каждую букву — каждый новый город = запрос геокодера
        Assert.DoesNotContain("широта", x);
    }
}
