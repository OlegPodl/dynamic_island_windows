using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-26ui: в настройках есть переключатель «тихо при полноэкранном», связанный с QuietDuringFullscreen.</summary>
public class Tv26uiTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Fact]
    public void Toggle_HasNameHandlersAndToggleStyle()
    {
        var doc = XDocument.Load(RepoFile(Path.Combine("UI", "SettingsWindow.xaml")));
        var box = doc.Descendants(Wpf + "CheckBox").Single(c => (string?)c.Attribute(X + "Name") == "QuietFullscreenBox");
        Assert.False(string.IsNullOrWhiteSpace((string?)box.Attribute("AutomationProperties.Name")));
        Assert.Equal("{StaticResource ToggleSwitch}", (string?)box.Attribute("Style"));
        Assert.Equal("QuietFullscreen_Changed", (string?)box.Attribute("Checked"));
        Assert.Equal("QuietFullscreen_Changed", (string?)box.Attribute("Unchecked"));
    }

    [Fact]
    public void CodeBehind_ReadsAndWritesSetting()
    {
        var cs = File.ReadAllText(RepoFile(Path.Combine("UI", "SettingsWindow.xaml.cs")));
        Assert.Contains("QuietFullscreenBox.IsChecked = settings.QuietDuringFullscreen;", cs);
        Assert.Contains("_settings.QuietDuringFullscreen = QuietFullscreenBox.IsChecked == true;", cs);
    }
}
