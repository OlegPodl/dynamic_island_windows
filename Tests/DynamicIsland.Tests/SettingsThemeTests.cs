using System.Windows.Media;
using DynamicIsland.UI;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-17: акцент окна настроек читается на фоне любой темы, даже если в Windows выбран чёрный или белый акцент.</summary>
public class SettingsThemeTests
{
    [Theory]
    [InlineData(0x00, 0x00, 0x00)] // чёрный акцент
    [InlineData(0x3A, 0x3A, 0x3A)] // тёмно-серый (как у владельца)
    [InlineData(0x00, 0x67, 0xC0)] // синий Windows 11
    public void DarkTheme_AccentBrightEnough(byte r, byte g, byte b)
    {
        var c = SettingsTheme.LightenTo(Color.FromRgb(r, g, b), 0.60);
        Assert.True(SettingsTheme.Luminance(c) >= 0.60, $"яркость {SettingsTheme.Luminance(c):F2}");
    }

    [Theory]
    [InlineData(0xFF, 0xFF, 0xFF)] // белый акцент
    [InlineData(0xFF, 0xD6, 0x0A)] // жёлтый
    public void LightTheme_AccentDarkEnough(byte r, byte g, byte b)
    {
        var c = SettingsTheme.DarkenTo(Color.FromRgb(r, g, b), 0.40);
        Assert.True(SettingsTheme.Luminance(c) <= 0.40, $"яркость {SettingsTheme.Luminance(c):F2}");
    }

    [Fact]
    public void ReadableAccent_IsLeftAsIs()
    {
        var blue = Color.FromRgb(0x00, 0x67, 0xC0); // на светлой теме и так тёмный
        Assert.Equal(blue, SettingsTheme.DarkenTo(blue, 0.40));
    }
}
