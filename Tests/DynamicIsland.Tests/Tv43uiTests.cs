using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-43ui: галочка «Заряд геймпада» в настройках.</summary>
public class Tv43uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void Settings_GamepadToggleIsWiredBothWays()
    {
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("x:Name=\"GamepadBox\"", x);
        Assert.Contains("Checked=\"Gamepad_Changed\"", x);
        Assert.Contains("AutomationProperties.Name=\"Заряд геймпада\"", x);
        Assert.Contains("расширенный режим до переподключения", x);   // подпись честная: чтение переключает режим DS4
        Assert.DoesNotContain("ничего не пишем", x);
        var s = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("GamepadBox.IsChecked = settings.GamepadBatteryEnabled", s);       // читаем в окно
        Assert.Contains("_settings.GamepadBatteryEnabled = GamepadBox.IsChecked == true", s); // пишем из окна
    }
}
