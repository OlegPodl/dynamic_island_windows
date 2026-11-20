using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-47ui: подключение уведомлений о сети и галочка в настройках.</summary>
public class Tv47uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void Settings_NetworkToggleIsWiredBothWays()
    {
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("x:Name=\"NetworkBox\"", x);
        Assert.Contains("Checked=\"Network_Changed\"", x);
        var s = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("NetworkBox.IsChecked = settings.ShowNetworkAlerts", s);
        Assert.Contains("_settings.ShowNetworkAlerts = NetworkBox.IsChecked == true", s);
    }

    [Fact]
    public void App_StartsNetworkServiceWithSettingAndDisposes()
    {
        var a = Src("App.xaml.cs");
        Assert.Contains("new NetworkAlertsService(Queue, () => Settings.ShowNetworkAlerts, Dispatcher)", a);
        Assert.Contains("_net.Start()", a);
        Assert.Contains("_net?.Dispose()", a);
    }
}
