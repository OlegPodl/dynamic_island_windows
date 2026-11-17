using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-33: кнопки перехода «плеер <-> главный экран» в раскрытой пилюле.</summary>
public class Tv33Tests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine(parts.Prepend(Root()).ToArray()));

    [Theory]
    [InlineData(true, false, true)]    // есть медиа, ничего не выбирали — плеер, как раньше
    [InlineData(true, true, false)]    // выбрали «домой» — часы/дата/лимит
    [InlineData(false, false, false)]  // медиа нет — часы
    [InlineData(false, true, false)]
    public void ShowPlayer(bool hasMedia, bool home, bool expected) =>
        Assert.Equal(expected, MainScreen.ShowPlayer(hasMedia, home));

    [Fact]
    public void Buttons_HaveAutomationIdNameAndTooltip()
    {
        XNamespace w = "http://schemas.microsoft.com/winfx/2006/xaml/presentation", x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var doc = XDocument.Parse(Src("UI", "IslandWindow.xaml"));
        foreach (var (id, click) in new[] { ("MediaHomeButton", "Home_Click"), ("HoverPlayerButton", "ToPlayer_Click") })
        {
            var b = doc.Descendants(w + "Button").Single(e => (string?)e.Attribute("AutomationProperties.AutomationId") == id);
            Assert.False(string.IsNullOrWhiteSpace((string?)b.Attribute("AutomationProperties.Name")));
            Assert.False(string.IsNullOrWhiteSpace((string?)b.Attribute("ToolTip")));
            Assert.Equal("{StaticResource IslandButton}", (string?)b.Attribute("Style"));
            Assert.Equal(click, (string?)b.Attribute("Click"));
        }
    }

    [Fact]
    public void Choice_ResetsOnCollapse_AndSwitchHasNoTimer()
    {
        var cs = Src("UI", "IslandWindow.xaml.cs");
        int a = cs.IndexOf("private void GoCompact()", StringComparison.Ordinal);
        int b = cs.IndexOf("private void GoHover()", StringComparison.Ordinal);
        Assert.Contains("_homeOverMedia = false;", cs.Substring(a, b - a)); // новое раскрытие — снова плеер

        int s = cs.IndexOf("private void SwitchMain", StringComparison.Ordinal);
        var body = cs.Substring(s, 300);
        Assert.Contains("catch (Exception ex)", body);
        Assert.DoesNotContain("Timer", body);
    }
}
