using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-76ui: строка статуса под полем «Город» (найдено / ошибка заметно), подсказка в поле, отписка при закрытии.</summary>
public class Tv76uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    private static double Luma(System.Windows.Media.Color c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;

    [Fact]
    public void ErrorColor_ReadableOnBothThemes_AndReddish()
    {
        var light = WeatherView.ErrorColor(true);
        var dark = WeatherView.ErrorColor(false);
        Assert.True(Luma(light) < 100, "на светлом фоне — тёмный");
        Assert.True(Luma(dark) > 140, "на тёмном фоне — светлый");
        Assert.True(light.R > light.G && light.R > light.B);
        Assert.True(dark.R > dark.G);
    }

    [Fact]
    public void Status_TextFromCore_ErrorHighlighted_EmptyHidden()
    {
        var c = Src("UI", "SettingsWindow.xaml.cs");
        int a = c.IndexOf("private void ShowPlace(WeatherPlace place)", StringComparison.Ordinal);
        var show = c.Substring(a, c.IndexOf("\n    }", a, StringComparison.Ordinal) - a);
        Assert.Contains("var text = place.Text;", show);
        Assert.Contains("string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible", show);
        Assert.Contains("if (place.IsError) WeatherPlaceText.Foreground = new SolidColorBrush(WeatherView.ErrorColor(_light));", show);
        Assert.Contains("SetResourceReference(TextBlock.ForegroundProperty, \"TextSecondary\")", show); // не ошибка — приглушённо
        Assert.Contains("place.IsError ? FontWeights.SemiBold : FontWeights.Normal", show);
    }

    [Fact]
    public void Subscribes_ShowsCurrent_UnsubscribesOnClose_IgnoresAfterClose()
    {
        var c = Src("UI", "SettingsWindow.xaml.cs");
        int sub = c.IndexOf("weather.PlaceChanged += OnPlaceChanged;", StringComparison.Ordinal);
        int now = c.IndexOf("ShowPlace(weather.Place);", StringComparison.Ordinal);
        Assert.True(now > 0 && sub > now, "сразу показать текущее, потом подписаться");
        int closed = c.IndexOf("Closed += (_, _) =>", StringComparison.Ordinal);
        Assert.Contains("w.PlaceChanged -= OnPlaceChanged;", c.Substring(closed, 500));
        int h = c.IndexOf("private void OnPlaceChanged(WeatherPlace place)", StringComparison.Ordinal);
        Assert.Contains("if (_closed) return;", c.Substring(h, 120));
        int theme = c.IndexOf("private void OnUserPreferenceChanged", StringComparison.Ordinal);
        Assert.Contains("ShowPlace(w.Place)", c.Substring(theme, 900)); // смена темы перекрашивает ошибку
    }

    [Fact]
    public void Xaml_CityPlaceholderFitsBox() // TV-80: подсказка не обрезается полем 200 px
    {
        var x = Src("UI", "SettingsWindow.xaml");
        int box = x.IndexOf("x:Name=\"WeatherCityBox\"", StringComparison.Ordinal);
        int tag = x.IndexOf("Tag=\"", box, StringComparison.Ordinal) + 5;
        string hint = x.Substring(tag, x.IndexOf('"', tag) - tag);
        Assert.Contains("Width=\"200\"", x.Substring(box, tag - box));
        Assert.True(hint.Length <= 16, $"подсказка «{hint}» длиннее 16 знаков — не влезет в 200 px");
    }

    [Fact]
    public void Xaml_PlaceholderAndStatusLine()
    {
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("Tag=\"Город, Страна\"", x); // TV-80: короткая подсказка влезает в поле 200 px
        Assert.Contains("<TextBlock x:Name=\"Placeholder\" Text=\"{TemplateBinding Tag}\"", x);
        Assert.Contains("<Condition Property=\"Text\" Value=\"\" />", x);
        Assert.Contains("<Condition Property=\"IsKeyboardFocused\" Value=\"False\" />", x);
        int box = x.IndexOf("x:Name=\"WeatherCityBox\"", StringComparison.Ordinal);
        int line = x.IndexOf("x:Name=\"WeatherPlaceText\"", StringComparison.Ordinal);
        Assert.True(line > box, "строка под полем");
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", x); // диктор прочитает «Город не найден»
    }
}
