using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-40ui/41ui: настройки питания и истории буфера, экран истории в пилюле.</summary>
public class Tv41uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void ClipList_IsAScreen_AndBackReturns()
    {
        var s = new ScreenStack();
        s.Open(IslandScreen.ClipList);
        Assert.Equal(IslandScreen.ClipList, s.Current);
        Assert.True(s.Back());
        Assert.Equal(IslandScreen.Main, s.Current);
    }

    [Fact]
    public void Copy_OnlyFromRowClick_NoTextInLog()
    {
        var s = Src("UI", "IslandWindow.Clip.cs");
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(s, @"\.Copy\(").Count); // единственный вызов — в обработчике клика
        Assert.Contains("MouseLeftButtonUp", s);
        Assert.DoesNotContain("entry.Text", s);   // полный текст UI не трогает, только Preview
        Assert.DoesNotContain("Log.Write($\"{", s);
        Assert.DoesNotContain("DispatcherTimer", s);
        Assert.Contains("_island.AttachClip(_clipboard)", Src("App.xaml.cs"));
    }

    [Fact]
    public void Settings_ToggleClearsAndResizes()
    {
        var s = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("ClipHistory?.SetEnabled(_settings.ClipboardHistoryEnabled)", s);
        Assert.Contains("ClipHistory?.Resize(", s);
        Assert.Contains("_settings.ShowPowerAlerts = PowerAlertsBox.IsChecked == true", s);
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("PowerAlertsBox", x);
        Assert.Contains("ClipboardBox", x);
        Assert.Contains("ClipSizeSlider", x);
    }

    [Fact]
    public void Buttons_HaveAutomationIds()
    {
        var x = Src("UI", "IslandWindow.xaml");
        foreach (var id in new[] { "HoverClipButton", "MediaClipButton", "ClipListBackButton", "ClipClearButton" })
            Assert.Contains($"AutomationProperties.AutomationId=\"{id}\"", x);
    }
}
