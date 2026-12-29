using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>настройки: три строки сочетаний плеера (пауза, следующий, предыдущий), конфликты по всем шести слотам.</summary>
public class Tv102uiTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Theory]
    [InlineData("Play")]
    [InlineData("Next")]
    [InlineData("Prev")]
    public void Row_HasControlsAndNoResetBecauseNoDefault(string pre)
    {
        var doc = XDocument.Load(RepoFile(Path.Combine("UI", "SettingsWindow.xaml")));
        var byName = doc.Descendants().Where(e => e.Attribute(X + "Name") != null).GroupBy(e => (string)e.Attribute(X + "Name")!).Select(g => g.First()).ToDictionary(e => (string)e.Attribute(X + "Name")!);
        foreach (var n in new[] { "HotkeyButton", "HotkeyHint", "HotkeyStatus", "HotkeyOffButton" })
            Assert.True(byName.ContainsKey(pre + n), pre + n);
        Assert.False(byName.ContainsKey(pre + "HotkeyResetButton"));
        Assert.Equal(pre + "HotkeyButton_Click", (string?)byName[pre + "HotkeyButton"].Attribute("Click"));
        Assert.Equal(pre + "HotkeyOff_Click", (string?)byName[pre + "HotkeyOffButton"].Attribute("Click"));
        Assert.False(string.IsNullOrWhiteSpace((string?)byName[pre + "HotkeyButton"].Attribute("AutomationProperties.Name")));
    }

    [Fact]
    public void PlayerRows_EmptyState_SaysNotSetWithoutOldDefaults()
    {
        var cs = File.ReadAllText(RepoFile(Path.Combine("UI", "SettingsWindow.xaml.cs")));
        var xaml = File.ReadAllText(RepoFile(Path.Combine("UI", "SettingsWindow.xaml")));
        foreach (var old in new[] { "Win+Alt+Space", "Win+Alt+Right", "Win+Alt+Left" })
        {
            Assert.DoesNotContain(old, xaml);
            Assert.DoesNotContain(old, cs);
        }
        Assert.Equal(3, cs.Split("\"Сочетание не задано — ").Length - 1);
        foreach (var pre in new[] { "Play", "Next", "Prev" })
            Assert.Contains($"{pre}HotkeyOffButton, null, {pre}HotkeyStatus", cs);
    }

    [Fact]
    public void MergeSecondsUnit_HasNoMinWidthGap()
    {
        var doc = XDocument.Load(RepoFile(Path.Combine("UI", "SettingsWindow.xaml")));
        var units = doc.Descendants(Wpf + "TextBlock").Where(e => (string?)e.Attribute("Text") == " с").ToList();
        Assert.True(units.Count >= 1);                                              // «склеивать повторы» и «тихий чат» (TV-169)
        Assert.All(units, u => Assert.Equal("0", (string?)u.Attribute("MinWidth")));
    }

    [Fact]
    public void CodeBehind_WiresAllThreeSlotsToAppApi()
    {
        var cs = File.ReadAllText(RepoFile(Path.Combine("UI", "SettingsWindow.xaml.cs")));
        foreach (var s in new[] {
            "HotkeySlot.PlayPause => PlayHotkeyButton", "HotkeySlot.NextTrack => NextHotkeyButton", "HotkeySlot.PrevTrack => PrevHotkeyButton",
            "App.SetPlayHotkey(gesture)", "App.SetNextHotkey(gesture)", "App.SetPrevHotkey(gesture)",
            "App.CurrentPlayHotkey, App.PlayHotkeyError", "App.CurrentNextHotkey, App.NextHotkeyError", "App.CurrentPrevHotkey, App.PrevHotkeyError",
            "Off(HotkeySlot.PlayPause)", "Off(HotkeySlot.NextTrack)", "Off(HotkeySlot.PrevTrack)",
            "BeginCapture(HotkeySlot.PlayPause)", "BeginCapture(HotkeySlot.NextTrack)", "BeginCapture(HotkeySlot.PrevTrack)",
            "HotkeyConflict.Find(slot, gesture, SavedText)" })
            Assert.Contains(s, cs);
        Assert.DoesNotContain("_settings.MicMuteHotkey);", cs.Substring(cs.IndexOf("TakenByOther(HotkeyGesture")).Split("Assign(")[0]);
    }

    [Fact]
    public void SavedText_CoversEverySlot()
    {
        var cs = File.ReadAllText(RepoFile(Path.Combine("UI", "SettingsWindow.xaml.cs")));
        var body = cs.Substring(cs.IndexOf("string? SavedText"));
        body = body.Substring(0, body.IndexOf("};"));
        foreach (var (slot, prop) in new[] { ("Toggle", "ToggleHotkey"), ("Text", "ScreenTextHotkey"), ("Mic", "MicMuteHotkey"),
                                              ("PlayPause", "PlayPauseHotkey"), ("NextTrack", "NextTrackHotkey"), ("PrevTrack", "PrevTrackHotkey"),
                                              ("Start", "StartHotkey"), ("Switcher", "SwitcherHotkey") })
            Assert.Contains(prop, body);
        Assert.Equal(8, System.Enum.GetValues<HotkeySlot>().Length);
    }

    [Fact]
    public void Conflict_PlayPauseVsNext_Detected()
    {
        var s = new AppSettings { NextTrackHotkey = "Win+Alt+Right" }; // по умолчанию выключено — сочетание назначено пользователем
        string? Saved(HotkeySlot k) => k switch
        {
            HotkeySlot.Toggle => s.ToggleHotkey, HotkeySlot.Text => s.ScreenTextHotkey, HotkeySlot.Mic => s.MicMuteHotkey,
            HotkeySlot.PlayPause => s.PlayPauseHotkey, HotkeySlot.NextTrack => s.NextTrackHotkey, _ => s.PrevTrackHotkey,
        };
        Assert.Equal("Плеер: следующий трек", HotkeyConflict.Find(HotkeySlot.PlayPause, HotkeyGesture.NextTrackDefault, Saved));
        Assert.Null(HotkeyConflict.Find(HotkeySlot.PlayPause, HotkeyGesture.PlayPauseDefault, Saved));
    }
}
