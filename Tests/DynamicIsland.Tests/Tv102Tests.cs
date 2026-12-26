using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>хоткеи плеера: пауза/плей, следующий, предыдущий трек без хаба — свои сочетания, без конфликтов, без хука и опроса.</summary>
public class Tv102Tests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Fact]
    public void Defaults_AreWinAlt_SpaceRightLeft()
    {
        Assert.Equal("Win+Alt+Space", HotkeyGesture.PlayPauseDefault.ToString());
        Assert.Equal("Win+Alt+Right", HotkeyGesture.NextTrackDefault.ToString());
        Assert.Equal("Win+Alt+Left", HotkeyGesture.PrevTrackDefault.ToString());
    }

    [Fact]
    public void PlayPauseDefault_IsSpace_BusyIsReportedNotSilent()
    {
        Assert.Equal(0x20, HotkeyGesture.PlayPauseDefault.VirtualKey);
        Assert.Equal(HotkeyModifiers.Win | HotkeyModifiers.Alt, HotkeyGesture.PlayPauseDefault.Modifiers);
        // Win+Alt+Space занято PowerToys Command Palette: отказ RegisterHotKey показывается ошибкой, а не молчит
        var g = File.ReadAllText(RepoFile("Services/GlobalHotkey.cs"));
        Assert.Contains("уже занято другой программой или Windows", g);
        Assert.Contains("hotkey: {Error}", g);
    }

    [Fact]
    public void AllSixDefaults_Distinct()
    {
        var all = new[] { HotkeyGesture.Default, HotkeyGesture.ScreenTextDefault, HotkeyGesture.MicMuteDefault,
            HotkeyGesture.PlayPauseDefault, HotkeyGesture.NextTrackDefault, HotkeyGesture.PrevTrackDefault };
        Assert.Equal(6, all.Distinct().Count());
    }

    [Fact]
    public void Settings_PlayerHotkeys_OffByDefault_SavedOnesKept()
    {
        var s = new AppSettings();
        foreach (var fresh in new[] { s, AppSettings.FromJson("{\"ToggleHotkey\":\"Win+Alt+I\"}") })
        {
            Assert.Equal("", fresh.PlayPauseHotkey); Assert.Equal("", fresh.NextTrackHotkey); Assert.Equal("", fresh.PrevTrackHotkey);
            Assert.Null(HotkeyGesture.Parse(fresh.PlayPauseHotkey)); // нечего регистрировать — нет и ошибки «занято»
        }
        var saved = AppSettings.FromJson("{\"PlayPauseHotkey\":\"Win+Alt+Space\",\"NextTrackHotkey\":\"Ctrl+Shift+F9\",\"PrevTrackHotkey\":\"Win+Alt+Left\"}");
        Assert.Equal("Win+Alt+Space", saved.PlayPauseHotkey); Assert.Equal("Ctrl+Shift+F9", saved.NextTrackHotkey); Assert.Equal("Win+Alt+Left", saved.PrevTrackHotkey);
    }

    [Fact]
    public void Settings_ExplicitNull_MeansOff_AndOffRoundTrips()
    {
        var s = AppSettings.FromJson("{\"PlayPauseHotkey\":null,\"NextTrackHotkey\":null,\"PrevTrackHotkey\":null}");
        Assert.Equal("", s.PlayPauseHotkey); Assert.Equal("", s.NextTrackHotkey); Assert.Equal("", s.PrevTrackHotkey);
        Assert.Null(HotkeyGesture.Parse(s.NextTrackHotkey));
    }

    [Theory]
    [InlineData(HotkeySlot.PlayPause)]
    [InlineData(HotkeySlot.NextTrack)]
    [InlineData(HotkeySlot.PrevTrack)]
    [InlineData(HotkeySlot.Start)]
    [InlineData(HotkeySlot.Switcher)]
    public void Conflict_NewSlots_SeeEachOtherAndOldOnes(HotkeySlot slot)
    {
        var saved = new System.Collections.Generic.Dictionary<HotkeySlot, string?>
        {
            [HotkeySlot.Toggle] = "Win+Alt+I", [HotkeySlot.Text] = "Win+Alt+O", [HotkeySlot.Mic] = "Win+Alt+U",
            [HotkeySlot.PlayPause] = "Win+Alt+Space", [HotkeySlot.NextTrack] = "Win+Alt+Right", [HotkeySlot.PrevTrack] = "Win+Alt+Left",
            [HotkeySlot.Start] = "Win+Alt+S", [HotkeySlot.Switcher] = "Win+Alt+A",
        };
        System.Func<HotkeySlot, string?> f = s => saved[s];
        foreach (var other in saved.Keys.Where(k => k != slot))
            Assert.Equal(HotkeyConflict.Name(other), HotkeyConflict.Find(slot, HotkeyGesture.Parse(saved[other])!, f));
        Assert.Null(HotkeyConflict.Find(slot, HotkeyGesture.Parse(saved[slot])!, f)); // своё же сочетание — не конфликт
        Assert.Null(HotkeyConflict.Find(slot, HotkeyGesture.Parse("Ctrl+Shift+F9")!, f));
    }

    [Fact]
    public void Conflict_OldThreeStringOverload_StillWorks()
    {
        Assert.Equal(HotkeyConflict.Name(HotkeySlot.Mic),
            HotkeyConflict.Find(HotkeySlot.Toggle, HotkeyGesture.MicMuteDefault, "Win+Alt+I", "Win+Alt+O", "Win+Alt+U"));
        Assert.Null(HotkeyConflict.Find(HotkeySlot.Toggle, HotkeyGesture.PlayPauseDefault, "Win+Alt+I", "Win+Alt+O", "Win+Alt+U"));
    }

    [Fact]
    public void Names_AllSlotsNamed_Distinct()
    {
        var names = System.Enum.GetValues<HotkeySlot>().Select(HotkeyConflict.Name).ToArray();
        Assert.Equal(8, names.Distinct().Count());
    }

    [Fact]
    public void Ids_Distinct()
    {
        var ids = new[] { 0x4449, 0x444A, 0x444B, 0x444C, 0x444D, 0x444E };
        var src = File.ReadAllText(RepoFile("Services/GlobalHotkey.cs"));
        Assert.Contains("PlayPauseId = 0x444C", src);
        Assert.Contains("NextTrackId = 0x444D", src);
        Assert.Contains("PrevTrackId = 0x444E", src);
        Assert.Equal(6, ids.Distinct().Count());
    }

    [Fact]
    public void Wiring_ThreeHotkeys_MediaCalls_SuspendResumeDispose_NoHooks()
    {
        var app = File.ReadAllText(RepoFile("App.xaml.cs"));
        Assert.Contains("MediaHotkey(GlobalHotkey.PlayPauseId, Settings.PlayPauseHotkey, m => m.TogglePlayPauseAsync())", app);
        Assert.Contains("MediaHotkey(GlobalHotkey.NextTrackId, Settings.NextTrackHotkey, m => m.NextAsync())", app);
        Assert.Contains("MediaHotkey(GlobalHotkey.PrevTrackId, Settings.PrevTrackHotkey, m => m.PreviousAsync())", app);
        Assert.Contains("_playHotkey?.Suspend(); _nextHotkey?.Suspend(); _prevHotkey?.Suspend();", app);
        Assert.Contains("_playHotkey?.Resume(); _nextHotkey?.Resume(); _prevHotkey?.Resume();", app);
        Assert.Contains("_playHotkey?.Dispose();", app);
        Assert.Contains("_nextHotkey?.Dispose();", app);
        Assert.Contains("_prevHotkey?.Dispose();", app);
        Assert.Contains("catch (Exception ex) { Log.Write($\"media hotkey failed: {ex.GetType().Name}\"); }", app);
        Assert.Contains("try { if (_media != null) await action(_media); }", app); // нет медиа — молча
        Assert.Contains("hk.Set(HotkeyGesture.Parse(saved));", app);
        Assert.Contains("Settings.PlayPauseHotkey = gesture?.ToString() ?? \"\";", app);
        Assert.Contains("Settings.NextTrackHotkey = gesture?.ToString() ?? \"\";", app);
        Assert.Contains("Settings.PrevTrackHotkey = gesture?.ToString() ?? \"\";", app);
    }
}
