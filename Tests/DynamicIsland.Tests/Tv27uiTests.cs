using System;
using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-27ui: тексты таймера и связка окна настроек/приложения с PomodoroTimer.</summary>
public class Tv27uiTests
{
    private static string Src(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative)));

    [Theory]
    [InlineData(1500, "25:00")]
    [InlineData(59.2, "01:00")]
    [InlineData(0, "00:00")]
    [InlineData(-5, "00:00")]
    [InlineData(3900, "1:05:00")]
    public void FormatRemaining(double sec, string expected) =>
        Assert.Equal(expected, PomodoroView.FormatRemaining(TimeSpan.FromSeconds(sec)));

    [Fact]
    public void Texts_PerState()
    {
        Assert.Equal("Не запущен", PomodoroView.StateText(PomodoroState.Idle, PomodoroPhase.Work));
        Assert.Equal("Перерыв", PomodoroView.StateText(PomodoroState.Running, PomodoroPhase.Break));
        Assert.Equal("Работа · пауза", PomodoroView.StateText(PomodoroState.Paused, PomodoroPhase.Work));
        Assert.Equal("Старт", PomodoroView.MainButtonText(PomodoroState.Idle));
        Assert.Equal("Пауза", PomodoroView.MainButtonText(PomodoroState.Running));
        Assert.Equal("Продолжить", PomodoroView.MainButtonText(PomodoroState.Paused));
        Assert.Contains("перерыв", PomodoroView.CompletedText(PomodoroPhase.Work).Body);
        Assert.Contains("рабочая", PomodoroView.CompletedText(PomodoroPhase.Break).Body);
    }

    [Fact]
    public void App_CompletedGoesThroughDispatcherWithTryCatch()
    {
        var cs = Src("App.xaml.cs");
        int i = cs.IndexOf("Pomodoro.Completed +=", StringComparison.Ordinal);
        Assert.True(i > 0);
        var block = cs.Substring(i, 600);
        Assert.Contains("Dispatcher.BeginInvoke", block);
        Assert.Contains("catch (Exception", block);
        Assert.Contains("Pomodoro.Dispose();", cs);
    }

    [Fact]
    public void Settings_TicksOnlyWhileRunningAndUnsubscribes()
    {
        var cs = Src(Path.Combine("UI", "SettingsWindow.xaml.cs"));
        Assert.Contains("else _pomoTick.Stop();", cs);
        Assert.Contains("_closed = true;", cs);
        Assert.Contains("if (_closed) return;", cs);
        Assert.Contains("App.Pomodoro.Changed -= OnPomodoroChanged;", cs);
        Assert.Contains("Dispatcher.BeginInvoke(new Action(UpdatePomodoro))", cs);
        Assert.Contains("catch (Exception ex) { Log.Write($\"pomodoro ui failed", cs);
    }
}
