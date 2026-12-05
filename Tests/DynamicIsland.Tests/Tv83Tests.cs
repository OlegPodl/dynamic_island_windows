using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-83: выбор цвета в настройках — тема пилюли (текст + фон); применяется сразу; обложка (TV-25) главнее.</summary>
public class Tv83Tests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    private static double ContrastOf(PillTheme t) =>
        CoverAccent.Contrast(CoverAccent.Luminance(t.TextR, t.TextG, t.TextB), CoverAccent.Luminance(t.BgR, t.BgG, t.BgB));

    [Fact]
    public void Presets_AreReadablePairs_WithOwnBackgrounds()
    {
        Assert.All(PillThemes.Presets, t => Assert.True(ContrastOf(t) >= 5.5, $"{t.Name}: {ContrastOf(t):F1}"));
        Assert.Equal(PillThemes.Presets.Length, PillThemes.Presets.Select(t => (t.BgR, t.BgG, t.BgB)).Distinct().Count());
        Assert.All(PillThemes.Presets, t => Assert.Equal(t, PillThemes.For(t.TextR, t.TextG, t.TextB)));
    }

    [Fact]
    public void DefaultWhite_StaysBlack()
    {
        Assert.Equal("#FFFFFF", new AppSettings().TextColor);
        var t = PillThemes.For(0xFF, 0xFF, 0xFF);
        Assert.Equal((0, 0, 0), ((int)t.BgR, (int)t.BgG, (int)t.BgB));
    }

    [Fact]
    public void OldSavedColor_BecomesTheme_WithoutMigration()
    {
        var s = AppSettings.FromJson("{\"TextColor\":\"#FFD60A\"}");
        Assert.Equal("#FFD60A", s.TextColor);
        var t = PillThemes.For(0xFF, 0xD6, 0x0A);
        Assert.Equal("Жёлтый", t.Name);
        Assert.NotEqual((0, 0, 0), ((int)t.BgR, (int)t.BgG, (int)t.BgB));
    }

    [Fact]
    public void CustomColor_GetsDarkBackgroundOfItsHue()
    {
        var t = PillThemes.For(0xFF, 0xE0, 0x60); // свой жёлтый
        Assert.True(t.BgR > t.BgB && t.BgG > t.BgB);
        Assert.True(ContrastOf(t) >= 4.5);
        Assert.Equal((0xFF, 0xE0, 0x60), ((int)t.TextR, (int)t.TextG, (int)t.TextB));
    }

    [Theory]
    [InlineData(0x80, 0x80, 0x80)] // серый — оттенка нет
    [InlineData(0x00, 0x00, 0x90)] // тёмный текст не читается на тёмном фоне того же тона
    public void CustomColor_WithoutUsableTint_KeepsBlack(int r, int g, int b)
    {
        var t = PillThemes.For((byte)r, (byte)g, (byte)b);
        Assert.Equal((0, 0, 0), ((int)t.BgR, (int)t.BgG, (int)t.BgB));
    }

    [Fact]
    public void Island_AppliesPair_AndCoverStaysOnTop()
    {
        var w = Src("UI", "IslandWindow.xaml.cs");
        Assert.Contains("_pillDefaultBackground = Frozen(Color.FromArgb(alpha, theme.BgR, theme.BgG, theme.BgB));", w);
        Assert.Contains("Pill.Background = _coverBackground ?? _pillDefaultBackground;", w);
        Assert.Contains("Resources[\"IslandText\"] = text;", w);
        Assert.Contains("Pill.Background = _coverBackground = Frozen(", w);
        Assert.Contains("_coverBackground = null;", w);
    }

    [Fact]
    public void Settings_SwatchShowsPair_AndAppliesLive()
    {
        var c = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("Background = Solid(t.BgR, t.BgG, t.BgB), Foreground = Solid(t.TextR, t.TextG, t.TextB)", c);
        Assert.Contains("ColorPreview.Background = Solid(theme.BgR, theme.BgG, theme.BgB);", c);
        Assert.Contains("_settings.TextColor = hex;", c);
        Assert.Contains("Text=\"Тема пилюли\"", Src("UI", "SettingsWindow.xaml"));
    }
}
