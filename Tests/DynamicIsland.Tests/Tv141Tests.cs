using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv141Tests
{
    private static string Here([CallerFilePath] string p = "") => p;

    [Fact]
    public void Settings_HotkeySection_WarnsAboutInterceptingPrograms()
    {
        var x = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "UI", "SettingsWindow.xaml"))).Replace("\r\n", "\n");
        int title = x.IndexOf("Text=\"Управление\" Style=\"{StaticResource SectionTitle}\"", System.StringComparison.Ordinal);
        int hint = x.IndexOf("x:Name=\"HotkeyInterceptHint\"", System.StringComparison.Ordinal);
        int firstHotkeyCard = x.IndexOf("AutomationProperties.Name=\"Сочетание клавиш", System.StringComparison.Ordinal);
        Assert.True(title > 0 && hint > title, "подсказка — сразу под заголовком раздела");
        Assert.True(firstHotkeyCard < 0 || hint < firstHotkeyCard, "подсказка раньше карточек сочетаний");
        var line = x.Substring(hint, 400);
        Assert.Contains("PowerToys, AutoHotkey, утилита ноутбука", line);
        Assert.Contains("TextWrapping=\"Wrap\"", line);
    }
}
