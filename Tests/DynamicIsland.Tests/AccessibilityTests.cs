using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-10: у каждой кнопки пилюли есть имя и идентификатор для экранного диктора и UI Automation.</summary>
public class AccessibilityTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Fact]
    public void EveryIslandButton_HasAutomationNameAndId()
    {
        var doc = XDocument.Load(RepoFile(Path.Combine("UI", "IslandWindow.xaml")));
        var buttons = doc.Descendants(Wpf + "Button").ToList();
        Assert.NotEmpty(buttons);

        var missing = buttons
            .Where(b => string.IsNullOrWhiteSpace((string?)b.Attribute("AutomationProperties.Name"))
                        || string.IsNullOrWhiteSpace((string?)b.Attribute("AutomationProperties.AutomationId")))
            .Select(b => (string?)b.Attribute("Click") ?? b.ToString().Split('\n')[0])
            .ToList();
        Assert.True(missing.Count == 0, "Кнопки без AutomationProperties.Name/AutomationId: " + string.Join(", ", missing));
    }

    [Fact]
    public void AutomationIds_AreUnique()
    {
        var doc = XDocument.Load(RepoFile(Path.Combine("UI", "IslandWindow.xaml")));
        var dupes = doc.Descendants(Wpf + "Button")
            .Select(b => (string?)b.Attribute("AutomationProperties.AutomationId"))
            .Where(id => !string.IsNullOrEmpty(id))
            .GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(dupes.Count == 0, "Повторяются AutomationId: " + string.Join(", ", dupes));
    }
}
