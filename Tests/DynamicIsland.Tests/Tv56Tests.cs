using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-56: длительности работы и перерыва Pomodoro меняются в настройках и сохраняются.</summary>
public class Tv56Tests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Theory]
    [InlineData(25, 1, 30)]
    [InlineData(25, -1, 20)]
    [InlineData(30, -1, 25)]
    [InlineData(10, -1, 9)]
    [InlineData(9, 1, 10)]
    [InlineData(10, 1, 15)]
    [InlineData(1, -1, 1)]       // ниже предела не уходим
    [InlineData(180, 1, 180)]    // выше предела не уходим
    [InlineData(178, 1, 180)]
    [InlineData(0, 1, 2)]        // мусор из файла прижимается к 1, потом шаг
    [InlineData(9999, -1, 175)]  // мусор прижимается к 180, потом шаг
    public void Step_StaysInLimits(int cur, int dir, int expected) => Assert.Equal(expected, PomodoroLimits.Step(cur, dir));

    [Theory]
    [InlineData(-5, 1)]
    [InlineData(0, 1)]
    [InlineData(25, 25)]
    [InlineData(181, 180)]
    public void Clamp_1to180(int v, int expected) => Assert.Equal(expected, PomodoroLimits.Clamp(v));

    [Fact]
    public void Defaults_MatchTimer()
    {
        Assert.Equal(PomodoroTimer.DefaultWork, PomodoroLimits.ToSpan(PomodoroLimits.DefaultWorkMinutes));
        Assert.Equal(PomodoroTimer.DefaultBreak, PomodoroLimits.ToSpan(PomodoroLimits.DefaultBreakMinutes));
        var s = new AppSettings();
        Assert.Equal(25, s.PomodoroWorkMinutes);
        Assert.Equal(5, s.PomodoroBreakMinutes);
    }

    [Fact]
    public void Settings_RoundTripThroughJson_AndEveryStepAcceptedByTimer()
    {
        var s = new AppSettings { PomodoroWorkMinutes = 50, PomodoroBreakMinutes = 15 };
        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s))!;
        Assert.Equal(50, back.PomodoroWorkMinutes);
        Assert.Equal(15, back.PomodoroBreakMinutes);
        // любое значение из пределов Configure принимает (MaxPhase 12 ч)
        var t = new PomodoroTimer();
        for (int m = PomodoroLimits.MinMinutes; m <= PomodoroLimits.MaxMinutes; m++) t.Configure(PomodoroLimits.ToSpan(m), PomodoroLimits.ToSpan(m));
        t.Dispose();
    }

    [Fact]
    public void Ui_AppliesViaConfigureOnlyWhenIdle_AndRestoredOnStartup()
    {
        var cs = Src("UI", "SettingsWindow.xaml.cs");
        int a = cs.IndexOf("private void PomoLength_Click", StringComparison.Ordinal);
        var body = cs.Substring(a, 1300);
        Assert.Contains("App.Pomodoro.State != PomodoroState.Idle", body);
        Assert.Contains("PomodoroLimits.Step(", body);
        Assert.Contains("App.Pomodoro.Configure(", body);
        Assert.Contains("PomodoroLengths.IsEnabled = state == PomodoroState.Idle;", cs);
        Assert.Contains("Pomodoro.Configure(PomodoroLimits.ToSpan(Settings.PomodoroWorkMinutes)", Src("App.xaml.cs"));
    }
}
