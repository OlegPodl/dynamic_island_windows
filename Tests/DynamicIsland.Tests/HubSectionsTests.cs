using System;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class HubSectionsTests
{
    [Theory]
    [InlineData(0, "Уведомления")]
    [InlineData(1, "Уведомления · 1")]
    [InlineData(20, "Уведомления · 20")]
    public void NotifHeader_CountOnlyWhenAny(int n, string expected) => Assert.Equal(expected, HubSections.NotifHeader(n));

    [Theory]
    [InlineData("Банк", "Вход", "Банк · Вход")]
    [InlineData("", "Вход", "Вход")]
    [InlineData("Банк", "  ", "Банк")]
    [InlineData(" Банк ", " Вход ", "Банк · Вход")]
    public void NotifTitle_NoDanglingSeparator(string app, string title, string expected) => Assert.Equal(expected, HubSections.NotifTitle(app, title));

    [Fact]
    public void PomodoroRow_Idle() => Assert.Equal(new HubSections.PomodoroRowView("Pomodoro", "Пауза"),
        HubSections.PomodoroRow(PomodoroState.Idle, PomodoroPhase.Work, TimeSpan.FromMinutes(25)));

    [Fact]
    public void PomodoroRow_RunningWork_ShowsRemaining()
    {
        var v = HubSections.PomodoroRow(PomodoroState.Running, PomodoroPhase.Work, TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(5));
        Assert.StartsWith("Фокус · ", v.Text);
        Assert.Equal("Пауза", v.PauseLabel);
        Assert.DoesNotContain("пауза", v.Text);
    }

    [Fact]
    public void PomodoroRow_PausedBreak_OffersResume()
    {
        var v = HubSections.PomodoroRow(PomodoroState.Paused, PomodoroPhase.Break, TimeSpan.FromMinutes(3));
        Assert.StartsWith("Перерыв · ", v.Text);
        Assert.EndsWith("· пауза", v.Text);
        Assert.Equal("Продолжить", v.PauseLabel);
    }
}

public class HubClipTextSettingTests
{
    [Fact]
    public void Default_IsOn() => Assert.True(new AppSettings().ShowHubClipText);

    [Fact]
    public void RoundTrips_Off()
    {
        var s = new AppSettings { ShowHubClipText = false };
        var back = AppSettings.FromJson(s.ToJson());
        Assert.False(back.ShowHubClipText);
    }

    [Fact]
    public void Hub_OffRendersNoTextAndShrinks()
    {
        var here = System.IO.Path.GetDirectoryName(Here())!;
        var ui = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(here, "..", "..", "UI", "IslandWindow.HubSections.cs")));
        Assert.Contains("if (!ShowHubClipText) return;", ui);
        var hub = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(here, "..", "..", "UI", "IslandWindow.Hub.cs")));
        Assert.Contains("HubSections.ClipTextShrink(ShowHubClipText)", hub);
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;

    [Fact]
    public void Shrink_OnlyWhenOff()
    {
        Assert.Equal(0, HubSections.ClipTextShrink(true));
        Assert.Equal(HubSections.ClipTextHeight, HubSections.ClipTextShrink(false));
    }
}
