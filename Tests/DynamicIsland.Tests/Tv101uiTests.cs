using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv101uiTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string RepoFile(string a, string b, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", a, b));

    [Fact]
    public void Toggle_InPomodoroCard_WithHandlersAndName()
    {
        var doc = XDocument.Load(RepoFile("UI", "SettingsWindow.xaml"));
        var box = doc.Descendants(Wpf + "CheckBox").Single(c => (string?)c.Attribute(X + "Name") == "PomodoroQuietBox");
        Assert.Equal("{StaticResource ToggleSwitch}", (string?)box.Attribute("Style"));
        Assert.Equal("PomodoroQuiet_Changed", (string?)box.Attribute("Checked"));
        Assert.Equal("PomodoroQuiet_Changed", (string?)box.Attribute("Unchecked"));
        Assert.False(string.IsNullOrWhiteSpace((string?)box.Attribute("AutomationProperties.Name")));
        // внутри той же карточки, что и таймер Pomodoro
        var card = box.Ancestors(Wpf + "Border").First();
        Assert.Contains(card.Descendants(Wpf + "Button"), b => (string?)b.Attribute(X + "Name") == "PomodoroMainButton");
    }

    [Fact]
    public void CodeBehind_ReadsAndWritesSetting()
    {
        var cs = File.ReadAllText(RepoFile("UI", "SettingsWindow.xaml.cs"));
        Assert.Contains("PomodoroQuietBox.IsChecked = settings.PomodoroQuiet;", cs);
        Assert.Contains("_settings.PomodoroQuiet = PomodoroQuietBox.IsChecked == true;\r\n        _apply();", cs.Replace("\r\n", "\n").Replace("\n", "\r\n"));
    }
}
