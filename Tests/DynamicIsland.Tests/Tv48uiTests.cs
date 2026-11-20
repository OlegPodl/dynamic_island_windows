using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-48ui: подключение уведомлений о скриншотах и галочка в настройках.</summary>
public class Tv48uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void Settings_ScreenshotToggleIsWiredAndAppliesLive()
    {
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("x:Name=\"ScreenshotBox\"", x);
        Assert.Contains("Checked=\"Screenshot_Changed\"", x);
        Assert.Contains("новом файле в Изображения\\Снимки экрана", x);
        var s = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("ScreenshotBox.IsChecked = settings.ShowScreenshotAlerts", s);
        Assert.Contains("_settings.ShowScreenshotAlerts = ScreenshotBox.IsChecked == true", s);
        Assert.Contains("Screenshots?.SetEnabled(_settings.ShowScreenshotAlerts)", s);
    }

    [Fact]
    public void App_StartsWithSettingAndDisposes()
    {
        var a = Src("App.xaml.cs");
        Assert.Contains("new ScreenshotAlertsService(Queue, Dispatcher)", a);
        Assert.Contains("_shots.SetEnabled(Settings.ShowScreenshotAlerts)", a);
        Assert.Contains("_shots?.Dispose()", a);
    }
}
