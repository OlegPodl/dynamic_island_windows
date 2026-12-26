using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class HotkeySlotsStartSwitcherTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    private static string? Saved(HotkeySlot s) => s switch
    {
        HotkeySlot.Start => "Win+Alt+S",
        HotkeySlot.Switcher => "Win+Alt+A",
        _ => null,
    };

    [Fact]
    public void Conflict_StartAndSwitcher_SeeEachOther()
    {
        Assert.Equal("Переключатель окон", HotkeyConflict.Find(HotkeySlot.Mic, HotkeyGesture.SwitcherDefault, Saved));
        Assert.Equal("Поиск приложений и файлов", HotkeyConflict.Find(HotkeySlot.Mic, HotkeyGesture.StartDefault, Saved));
        Assert.Equal("Поиск приложений и файлов", HotkeyConflict.Find(HotkeySlot.Switcher, HotkeyGesture.StartDefault, Saved));
        Assert.Null(HotkeyConflict.Find(HotkeySlot.Start, HotkeyGesture.StartDefault, Saved)); // само с собой — не конфликт
    }

    [Fact]
    public void Settings_WiredForBothSlots()
    {
        var c = Src("UI", "SettingsWindow.xaml.cs");
        Assert.Contains("HotkeySlot.Start => _settings.StartHotkey", c);
        Assert.Contains("HotkeySlot.Switcher => _settings.SwitcherHotkey", c);
        Assert.Contains("App.SetStartHotkey(gesture)", c);
        Assert.Contains("App.SetSwitcherHotkey(gesture)", c);
        Assert.Contains("Reset(HotkeySlot.Start, HotkeyGesture.StartDefault)", c);
        Assert.Contains("Reset(HotkeySlot.Switcher, HotkeyGesture.SwitcherDefault)", c);
        Assert.Contains("HotkeySlot.Start => StartHotkeyButton", c);
        Assert.Contains("HotkeySlot.Switcher => SwitcherHotkeyStatus", c);
        var x = Src("UI", "SettingsWindow.xaml");
        foreach (var n in new[] { "Start", "Switcher" })
            foreach (var part in new[] { "HotkeyButton", "HotkeyHint", "HotkeyStatus", "HotkeyResetButton", "HotkeyOffButton" })
                Assert.Contains($"x:Name=\"{n}{part}\"", x);
    }
}
