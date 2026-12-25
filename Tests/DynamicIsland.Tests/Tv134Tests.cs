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

public class Tv134CoverMorphTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file)));

    private static readonly Motion Normal = MotionPolicy.For(false, true);
    private static readonly Motion Off = MotionPolicy.For(false, false);

    [Fact]
    public void Runs_OnlyWithMusicCoverAndVisiblePlayer()
    {
        Assert.True(CoverMorph.ShouldRun(true, true, true, Normal));
        Assert.False(CoverMorph.ShouldRun(false, true, true, Normal));  // музыки нет
        Assert.False(CoverMorph.ShouldRun(true, false, true, Normal));  // нет обложки
        Assert.False(CoverMorph.ShouldRun(true, true, false, Normal));  // PiP или страница уведомлений — плеера нет
    }

    [Fact]
    public void NoAnimations_NoMorph() => Assert.False(CoverMorph.ShouldRun(true, true, true, Off));

    [Fact]
    public void Ui_GhostIsEventOnly_AndAlwaysCleanedUp()
    {
        var m = Src("UI", "IslandWindow.CoverMorph.cs");
        Assert.DoesNotContain("DispatcherTimer", m);
        Assert.DoesNotContain("RepeatBehavior", m);
        Assert.Contains("CoverGhost.Visibility = Visibility.Collapsed;", m);
        Assert.Contains("compact.Y = (CompactMediaSize.Height - compact.Height) / 2;", m);
        var w = Src("UI", "IslandWindow.xaml.cs");
        Assert.Contains("CancelCoverGhost();\n        DepthTransition(_currentLayer, target);", w.Replace("\r\n", "\n"));
        Assert.Contains("if (fromCompact) MorphCover(true);", w);
        Assert.Contains("if (fromHub) MorphCover(false);", w);
        Assert.Contains("x:Name=\"CoverGhost\"", Src("UI", "IslandWindow.xaml"));
    }
}

public class Tv134HoldFillTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    [Fact]
    public void HoldFill_ReplacesFrozenTemplateTransformBeforeAnimating()
    {
        // живая проверка поймала: ScaleTransform из шаблона заморожен, BeginAnimation по нему бросает InvalidOperationException
        var m = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "UI", "IslandWindow.HubMotion.cs")));
        Assert.Contains("ScaleTransform { IsFrozen: false }", m);
        Assert.Contains("fill.RenderTransform = t = new ScaleTransform(0, 1);", m);
    }
}

public class Tv134SeekTipTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    [Fact]
    public void HubProgress_IsSeekable_OnlyWhenSourceAllows()
    {
        var w = Src("UI", "IslandWindow.xaml.cs");
        Assert.Contains("HubProgress.IsHitTestVisible = show && p!.CanSeek;", w);
        Assert.Contains("BeginSeek(MediaProgress, FractionAtMouse(e), e);", w);
        Assert.Contains("if (_media?.Progress is not { HasDuration: true, CanSeek: true }) return;", w);
        var x = Src("UI", "IslandWindow.xaml");
        Assert.Contains("MouseLeftButtonDown=\"HubProgress_Down\"", x);
        Assert.Contains("LostMouseCapture=\"HubProgress_Lost\"", x);
        Assert.Contains("x:Name=\"HubSeekTip\" Visibility=\"Collapsed\"", x);
    }

    [Fact]
    public void SeekTip_ShownOnlyWhileHeld_NoTimers()
    {
        var m = Src("UI", "IslandWindow.HubMotion.cs");
        Assert.Contains("if (_progressDragging) ShowSeekTip(true);", m);
        Assert.Contains("HideSeekTip();\n        EndSeek(HubProgress", m);
        Assert.Contains("HideSeekTip();\n        Progress_Lost(sender, e);", m);
        Assert.DoesNotContain("DispatcherTimer", m);
        Assert.Contains("TrackProgress.Format(TimeSpan.FromSeconds(p.Duration.TotalSeconds * _progressFraction))", m);
    }

    [Fact]
    public void BothBarsFollowTheDrag()
    {
        var w = Src("UI", "IslandWindow.xaml.cs");
        Assert.Contains("RenderHubProgress(p, p is { HasDuration: true } ? (_progressDragging ? _progressFraction : SeekAwareFraction(p)) : 0);", w);
    }
}

public class Tv134DepthTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    [Fact]
    public void Moves()
    {
        Assert.Equal(DepthMove.Dive, LayerDepth.For(true, false, false, true));
        Assert.Equal(DepthMove.Return, LayerDepth.For(false, true, true, false));
        Assert.Equal(DepthMove.None, LayerDepth.For(false, false, true, false)); // из свёрнутой пилюли в хаб — без эффекта (там перелёт обложки)
        Assert.Equal(DepthMove.None, LayerDepth.For(true, false, false, false)); // хаб → свёрнутая
        Assert.Equal(DepthMove.None, LayerDepth.For(true, false, true, false));  // хаб → хаб
        Assert.Equal(DepthMove.None, LayerDepth.For(false, true, false, true));  // подэкран → подэкран
    }

    [Fact]
    public void Ui_UsesDepth_NoBlurNoTimers_ResetsAfterwards()
    {
        var m = Src("UI", "IslandWindow.HubMotion.cs");
        Assert.Contains("FillBehavior = FillBehavior.Stop", m);
        Assert.Contains("if (ms <= 60) return;", m);
        Assert.DoesNotContain("BlurEffect", m);
        Assert.DoesNotContain("DispatcherTimer", m);
        Assert.Contains("DepthTransition(_currentLayer, target);\n        _currentLayer = target;", Src("UI", "IslandWindow.xaml.cs"));
    }
}

public class Tv133FirstLayoutTests
{
    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;

    [Fact]
    public void FirstLoad_AlwaysAppliesLayout_EvenForDefault()
    {
        var s = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Here())!, "..", "..", "UI", "IslandWindow.HubEdit.cs"))).Replace("\r\n", "\n");
        Assert.Contains("if (_tilesApplied && layout.Cells.SequenceEqual(_tileLayout.Cells)) return;", s);
        Assert.Contains("_tilesApplied = true;\n        _tileLayout = layout;", s);
    }
}

public class Tv134aSeekTipContrastTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    [Fact]
    public void SeekTip_IsOpaqueAndContrasting()
    {
        var x = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "UI", "IslandWindow.xaml")));
        int i = x.IndexOf("x:Name=\"HubSeekTip\"", System.StringComparison.Ordinal);
        Assert.True(i > 0);
        var tip = x.Substring(i, x.IndexOf("</Border>", i, System.StringComparison.Ordinal) - i);
        Assert.Contains("Background=\"#FF1E1E1E\"", tip);          // непрозрачный фон (альфа FF): строка исполнителя под ним не просвечивает
        Assert.Contains("BorderBrush=\"{DynamicResource IslandAccent}\"", tip);
        Assert.Contains("Foreground=\"White\"", tip);
        Assert.DoesNotContain("Opacity=", tip);
    }
}
