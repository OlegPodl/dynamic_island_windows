using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-49ui: подключение уведомлений о загрузках и галочка в настройках.</summary>
public class Tv49uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void Settings_DownloadToggleIsWiredAndAppliesLive()
    {
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("x:Name=\"DownloadBox\"", x);
        Assert.Contains("Checked=\"Download_Changed\"", x);
        Assert.Contains("когда файл в папке Загрузки докачан", x);
        var s = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("DownloadBox.IsChecked = settings.ShowDownloadAlerts", s);
        Assert.Contains("_settings.ShowDownloadAlerts = DownloadBox.IsChecked == true", s);
        Assert.Contains("Downloads?.SetEnabled(_settings.ShowDownloadAlerts)", s);
    }

    [Fact]
    public void App_StartsWithSettingAndDisposes()
    {
        var a = Src("App.xaml.cs");
        Assert.Contains("new DownloadAlertsService(Queue, Dispatcher)", a);
        Assert.Contains("_dl.SetEnabled(Settings.ShowDownloadAlerts)", a);
        Assert.Contains("_dl?.Dispose()", a);
    }
}
