using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>в настройках есть переключатель «не прятать над браузером» (ShowOverBrowserFullscreen), активный только при включённом «Тихо».</summary>
public class Tv100uiTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Fact]
    public void Toggle_HasNameHandlersAndToggleStyle()
    {
        var doc = XDocument.Load(RepoFile(Path.Combine("UI", "SettingsWindow.xaml")));
        var box = doc.Descendants(Wpf + "CheckBox").Single(c => (string?)c.Attribute(X + "Name") == "OverBrowserBox");
        Assert.False(string.IsNullOrWhiteSpace((string?)box.Attribute("AutomationProperties.Name")));
        Assert.Equal("{StaticResource ToggleSwitch}", (string?)box.Attribute("Style"));
        Assert.Equal("OverBrowser_Changed", (string?)box.Attribute("Checked"));
        Assert.Equal("OverBrowser_Changed", (string?)box.Attribute("Unchecked"));
    }

    [Fact]
    public void CodeBehind_ReadsWritesAndDependsOnQuiet()
    {
        var cs = File.ReadAllText(RepoFile(Path.Combine("UI", "SettingsWindow.xaml.cs")));
        Assert.Contains("OverBrowserBox.IsChecked = settings.ShowOverBrowserFullscreen;", cs);
        Assert.Contains("_settings.ShowOverBrowserFullscreen = OverBrowserBox.IsChecked == true;", cs);
        Assert.Contains("OverBrowserBox.IsEnabled = settings.QuietDuringFullscreen;", cs);
        Assert.Contains("OverBrowserBox.IsEnabled = _settings.QuietDuringFullscreen;", cs);
    }
}
