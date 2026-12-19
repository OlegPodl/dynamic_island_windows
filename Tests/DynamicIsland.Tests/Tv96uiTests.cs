using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Индикатор «микрофон выключен» в пилюле и строка сочетания в настройках с проверкой трёх сочетаний.</summary>
public class Tv96uiTests
{
    private static string Src(string a, string b, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", a, b));

    private const string Toggle = "Win+Alt+I", Text = "Win+Alt+O", Mic = "Win+Alt+U";

    [Fact]
    public void Conflict_FreeGesture_IsNull()
    {
        var g = new HotkeyGesture(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 'M');
        Assert.Null(HotkeyConflict.Find(HotkeySlot.Mic, g, Toggle, Text, Mic));
    }

    [Theory]
    [InlineData(HotkeySlot.Mic, "Win+Alt+I", "Скрыть или показать пилюлю")]
    [InlineData(HotkeySlot.Mic, "Win+Alt+O", "Текст с экрана")]
    [InlineData(HotkeySlot.Text, "Win+Alt+U", "Микрофон вкл/выкл")]
    [InlineData(HotkeySlot.Text, "Win+Alt+I", "Скрыть или показать пилюлю")]
    [InlineData(HotkeySlot.Toggle, "Win+Alt+U", "Микрофон вкл/выкл")]
    [InlineData(HotkeySlot.Toggle, "Win+Alt+O", "Текст с экрана")]
    public void Conflict_NamesTheOtherAction(HotkeySlot slot, string gesture, string expected) =>
        Assert.Equal(expected, HotkeyConflict.Find(slot, HotkeyGesture.Parse(gesture)!, Toggle, Text, Mic));

    [Fact]
    public void Conflict_OwnCurrentGesture_IsNotAConflict()
    {
        // то же сочетание на то же действие (повторное назначение) — не конфликт
        Assert.Null(HotkeyConflict.Find(HotkeySlot.Mic, HotkeyGesture.Parse(Mic)!, Toggle, Text, Mic));
        Assert.Null(HotkeyConflict.Find(HotkeySlot.Text, HotkeyGesture.Parse(Text)!, Toggle, Text, Mic));
    }

    [Fact]
    public void Conflict_SwitchedOffAction_DoesNotBlock()
    {
        // другое действие выключено ("" или null) — сочетание свободно
        var g = HotkeyGesture.Parse(Toggle)!;
        Assert.Null(HotkeyConflict.Find(HotkeySlot.Mic, g, "", Text, Mic));
        Assert.Null(HotkeyConflict.Find(HotkeySlot.Mic, g, null, Text, Mic));
    }

    [Fact]
    public void Defaults_DoNotCollide()
    {
        var all = new[] { HotkeyGesture.Default, HotkeyGesture.ScreenTextDefault, HotkeyGesture.MicMuteDefault };
        Assert.Equal(3, System.Linq.Enumerable.Count(System.Linq.Enumerable.Distinct(all)));
    }

    [Fact]
    public void Settings_HasMicRow_AndPassesAllThreeSettingsToConflictCheck()
    {
        var x = Src("UI", "SettingsWindow.xaml");
        foreach (var n in new[] { "MicHotkeyButton", "MicHotkeyHint", "MicHotkeyStatus", "MicHotkeyResetButton", "MicHotkeyOffButton" })
            Assert.Contains($"x:Name=\"{n}\"", x);
        Assert.Contains("Click=\"MicHotkeyButton_Click\"", x);
        Assert.Contains("Click=\"MicHotkeyReset_Click\"", x);
        Assert.Contains("Click=\"MicHotkeyOff_Click\"", x);
        var c = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("HotkeyConflict.Find(slot, gesture, SavedText)", c); // TV-102ui: все шесть слотов через SavedText
        Assert.Contains("HotkeySlot.Mic => _settings.MicMuteHotkey", c);
        Assert.Contains("else if (slot == HotkeySlot.Mic) App.SetMicHotkey(gesture);", c);
        Assert.Contains("HotkeyGesture.MicMuteDefault", c);
        Assert.Contains("App.CurrentMicHotkey, App.MicHotkeyError", c);
    }

    [Fact]
    public void Xaml_IndicatorInCompactMediaAndHub_HiddenByDefault()
    {
        var x = Src("UI", "IslandWindow.xaml");
        foreach (var n in new[] { "CompactMicOff", "MediaMicOff", "HubMicOff" })
        {
            Assert.Matches($"x:Name=\"{n}\"[^>]*Visibility=\"Collapsed\"", x);
            Assert.Contains($"AutomationProperties.AutomationId=\"{n}\"", x);
        }
        Assert.Contains("Микрофон выключен", x);
    }

    [Fact]
    public void Code_IndicatorFollowsEventOnly_NoTimers()
    {
        var c = Src("UI", "IslandWindow.Mic.cs");
        Assert.Contains("hud.MicMuteChanged += SetMicOff;", c);
        Assert.Contains("SetMicOff(hud.IsMicMuted);", c);
        Assert.Contains("muted == true ? Visibility.Visible : Visibility.Collapsed", c); // null (нет устройства) — значка нет
        Assert.DoesNotContain("DispatcherTimer", c);
        Assert.DoesNotContain("Storyboard", c);
        Assert.Contains("AttachMic(hud);", Src("UI", "IslandWindow.Hud.cs"));
    }
}
