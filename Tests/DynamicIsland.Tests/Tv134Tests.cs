using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv134Tests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file)));

    // ---- MotionPolicy ----
    [Fact]
    public void QuickMs_FollowsMotion()
    {
        Assert.Equal(0, MotionPolicy.QuickMs(MotionPolicy.For(false, false)));   // системные анимации выключены — сразу
        Assert.Equal(0, MotionPolicy.QuickMs(MotionPolicy.For(true, false)));
        Assert.Equal(140, MotionPolicy.QuickMs(MotionPolicy.For(true, true)));   // спокойный — короче, без отскока
        Assert.Equal(200, MotionPolicy.QuickMs(MotionPolicy.For(false, true)));
    }

    [Fact]
    public void HoldMs_IsReasonable() => Assert.InRange(MotionPolicy.HoldMs, 400, 1000);

    // ---- HoldGuard ----
    [Fact]
    public void Hold_MouseClickWithoutHold_DoesNotCommit()
    {
        var g = new HoldGuard();
        g.MouseDown();
        Assert.False(g.ClickShouldCommit());
    }

    [Fact]
    public void Hold_KeyboardOrAutomationClick_CommitsAtOnce()
    {
        var g = new HoldGuard();
        Assert.True(g.ClickShouldCommit());
    }

    [Fact]
    public void Hold_FlagConsumedByClick_NextAutomationClickCommits()
    {
        var g = new HoldGuard();
        g.MouseDown();
        Assert.False(g.ClickShouldCommit());
        Assert.True(g.ClickShouldCommit());
    }

    [Fact]
    public void Hold_LeaveWithoutRelease_ResetsFlag()
    {
        var g = new HoldGuard();
        g.MouseDown();
        g.Reset();
        Assert.True(g.ClickShouldCommit());
    }

    // ---- проводка в UI ----
    [Fact]
    public void Ui_StopChipIsHoldToConfirm()
    {
        var x = Src("UI", "IslandWindow.xaml");
        Assert.Contains("PreviewMouseLeftButtonDown=\"HubStop_Down\"", x);
        Assert.Contains("PreviewMouseLeftButtonUp=\"HubStop_Up\"", x);
        Assert.Contains("MouseLeave=\"HubStop_Up\"", x);
        Assert.Contains("x:Name=\"HoldFill\"", x);
        var s = Src("UI", "IslandWindow.HubSections.cs");
        Assert.Contains("if (!_stopHold.ClickShouldCommit()) return;", s);
        var m = Src("UI", "IslandWindow.HubMotion.cs");
        Assert.Contains("TimeSpan.FromMilliseconds(MotionPolicy.HoldMs)", m);
        Assert.Contains("if (!b.IsMouseOver || !b.IsPressed) return;", m);
    }

    [Fact]
    public void Ui_NotifRowExpandsOnTap_OthersHidden_NoTimers()
    {
        var s = Src("UI", "IslandWindow.HubSections.cs");
        Assert.Contains("ToggleNotifRow(row, text)", s);
        var m = Src("UI", "IslandWindow.HubMotion.cs");
        Assert.Contains("other.Visibility = open ? Visibility.Collapsed : Visibility.Visible;", m);
        Assert.Contains("TextWrapping.Wrap", m);
        Assert.DoesNotContain("DispatcherTimer", m);
        Assert.DoesNotContain("BlurEffect", m);
    }

    [Fact]
    public void Ui_PomodoroRowAnimatesOnlyOnStateChange()
    {
        var s = Src("UI", "IslandWindow.HubSections.cs");
        Assert.Contains("if (_pomoRowIdle != idle) { _pomoRowIdle = idle; AnimatePomoRowSwap(idle); }", s);
        Assert.Contains("x:Name=\"HubPomoChips\"", Src("UI", "IslandWindow.xaml"));
    }
}

public class Tv134DoneMarkTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file)));

    [Fact]
    public void Pomodoro_Completion_IsCelebrated_WithCheckGlyph()
    {
        var a = Src(".", "App.xaml.cs");
        Assert.Contains("Glyph = \"\\uE73E\", Celebrate = true", a);
        Assert.False(new IslandItem().Celebrate);
    }

    [Fact]
    public void DoneMark_RunsOnceAndResetsForEveryNotification()
    {
        var w = Src("UI", "IslandWindow.xaml.cs");
        Assert.Contains("PlayDoneMark(item.Celebrate);", w);
        var m = Src("UI", "IslandWindow.HubMotion.cs");
        Assert.Contains("if (!celebrate) return;", m);
        Assert.Contains("if (ms == 0) return;", m);
        Assert.Contains("NotifBoxBrush.Color = BoxRest;", m);
        Assert.DoesNotContain("RepeatBehavior", m); // одноразово, не по кругу
        Assert.DoesNotContain("Forever", m);
    }
}
