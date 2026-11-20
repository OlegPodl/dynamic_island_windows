using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Умолчания настроек одним тестом (раньше — по тесту на каждую настройку в разных файлах). Старый settings.json без полей получает их.</summary>
public class SettingsDefaultsTests
{
    [Fact]
    public void Defaults_AndOldFileKeepsThem()
    {
        foreach (var s in new[] { new AppSettings(), AppSettings.FromJson("{\"Opacity\":0.5}") })
        {
            Assert.True(s.QuietDuringFullscreen);
            Assert.True(s.ShowPowerAlerts);
            Assert.True(s.ClipboardHistoryEnabled);
            Assert.Equal(10, s.ClipboardHistorySize);
        }
        Assert.False(AppSettings.FromJson("{\"QuietDuringFullscreen\":false}").QuietDuringFullscreen);
    }
}
