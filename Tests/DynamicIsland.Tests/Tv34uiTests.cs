using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-34ui: полоса с кнопками под миниатюрой PiP и автоскрытие настоящего окна.</summary>
public class Tv34uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void Layout_StripAddsHeightBelowVideo_ThumbUnchanged()
    {
        var a = PipLayout.Compute(1280, 720, 330, 42, 1920, 1.0)!.Value;
        var b = PipLayout.Compute(1280, 720, 330, 42, 1920, 1.0, PipLayout.StripDip)!.Value;
        Assert.Equal(a.Host.H + PipLayout.StripDip, b.Host.H);
        Assert.Equal(a.Thumb, b.Thumb);
        var c = PipLayout.Compute(1280, 720, 660, 84, 3840, 2.0, PipLayout.StripDip)!.Value;
        Assert.Equal(b.Host.H * 2, c.Host.H);
    }

    [Fact]
    public void Island_HidesPipOnAppear_AndWiresBothButtons()
    {
        var s = Src("UI", "IslandWindow.Pip.cs");
        Assert.Contains("_pip.Hide()", s);
        Assert.Contains("new PipHostWindow(PipShowClicked, PipReturnClicked, PipHostHover)", s);
        Assert.Contains("ReturnToTabAsync()", s);
        Assert.Contains("_pip?.Show()", s);
        Assert.DoesNotContain("DispatcherTimer", s);
    }

    [Fact]
    public void Island_ReturnFailureIsSoft_AndDormantRestoresWindow()
    {
        var s = Src("UI", "IslandWindow.Pip.cs");
        Assert.Contains("if (!ok) PipShowClicked();", s);
        Assert.Contains("_pip.IsHidden) _pip.Show();", s);
    }

    [Fact]
    public void Host_ButtonsHaveAutomationIdAndTooltip()
    {
        var s = Src("UI", "PipHostWindow.cs");
        Assert.Contains("PipShowButton", s);
        Assert.Contains("PipReturnButton", s);
        Assert.Contains("SetAutomationId", s);
        Assert.Contains("ToolTip", s);
    }
}
