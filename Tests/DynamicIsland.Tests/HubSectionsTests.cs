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
