using System;
using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>игровая сессия: старт при скрытой пилюле, конец при показе или смене процесса, короткие не считаются.</summary>
public class Tv97Tests
{
    private static readonly DateTime T0 = new(2026, 12, 19, 20, 0, 0, DateTimeKind.Utc);
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Fact]
    public void Wiring_SessionFedFromExistingFullscreenTick_NoNewTimer()
    {
        var app = File.ReadAllText(RepoFile("App.xaml.cs"));
        Assert.Contains("Session.Next(hide, p.Pid, Interop.FullscreenState.GameName", app);
        Assert.Contains("Session.Reset(", app);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(app, "_fsTimer = new").Count);
        Assert.Contains("fpid = (int)pid;", File.ReadAllText(RepoFile("Interop/FullscreenState.cs")));
    }

    private static string? Name(int pid) => "Game" + pid;

    [Fact]
    public void Hidden_StartsSession_WithName()
    {
        var g = new GameSession(); string? n = null; DateTime? st = null;
        g.SessionStarted += (a, b) => { n = a; st = b; };
        g.Next(true, 7, Name, T0);
        Assert.True(g.Active); Assert.Equal("Game7", n); Assert.Equal(T0, st);
    }

    [Fact]
    public void NotHidden_NoSession()
    {
        var g = new GameSession(); g.Next(false, 7, Name, T0);
        Assert.False(g.Active);
    }

    [Fact]
    public void Show_EndsSession_WithDuration()
    {
        var g = new GameSession(); string? n = null; TimeSpan d = default;
        g.SessionEnded += (a, b) => { n = a; d = b; };
        g.Next(true, 7, Name, T0);
        g.Next(true, 7, Name, T0.AddMinutes(30));
        g.Next(false, 7, Name, T0.AddMinutes(45));
        Assert.True(g.Active); // льгота: ждём возврата
        g.Next(false, 7, Name, T0.AddMinutes(45).AddSeconds(12));
        Assert.False(g.Active); Assert.Equal("Game7", n); Assert.Equal(TimeSpan.FromMinutes(45), d); // до ухода, не до конца льготы
    }

    [Fact]
    public void Short_UnderMinute_NotReported()
    {
        var g = new GameSession(); int ended = 0; g.SessionEnded += (_, _) => ended++;
        g.Next(true, 7, Name, T0);
        g.Next(false, 7, Name, T0.AddSeconds(59));
        g.Next(false, 7, Name, T0.AddSeconds(80));
        Assert.Equal(0, ended);
        g.Next(true, 7, Name, T0.AddSeconds(100));
        g.Next(false, 7, Name, T0.AddSeconds(160));
        g.Next(false, 7, Name, T0.AddSeconds(180));
        Assert.Equal(1, ended); // ровно минута — считается
    }

    [Fact]
    public void Grace_ReturnWithin10s_ContinuesSameSession()
    {
        var g = new GameSession(); int started = 0, ended = 0;
        g.SessionStarted += (_, _) => started++; g.SessionEnded += (_, _) => ended++;
        g.Next(true, 7, Name, T0);
        g.Next(false, 7, Name, T0.AddMinutes(5));
        g.Next(false, 7, Name, T0.AddMinutes(5).AddSeconds(6));
        g.Next(true, 7, Name, T0.AddMinutes(5).AddSeconds(8));
        Assert.True(g.Active); Assert.Equal(T0, g.Start); Assert.Equal(1, started); Assert.Equal(0, ended);
        // второй уход считается заново от нового момента ухода
        g.Next(false, 7, Name, T0.AddMinutes(9));
        g.Next(false, 7, Name, T0.AddMinutes(9).AddSeconds(10));
        Assert.True(g.Active);
        g.Next(false, 7, Name, T0.AddMinutes(9).AddSeconds(11));
        Assert.False(g.Active); Assert.Equal(1, ended);
    }

    [Fact]
    public void Grace_ReturnAfter10s_NewSession_OldEndsAtDeparture()
    {
        var g = new GameSession(); TimeSpan d = default; int started = 0; g.SessionEnded += (_, b) => d = b; g.SessionStarted += (_, _) => started++;
        g.Next(true, 7, Name, T0);
        g.Next(false, 7, Name, T0.AddMinutes(5));
        g.Next(true, 7, Name, T0.AddMinutes(5).AddSeconds(11)); // тик пропущен — вернулись позже льготы
        Assert.Equal(TimeSpan.FromMinutes(5), d); Assert.Equal(2, started);
        Assert.Equal(T0.AddMinutes(5).AddSeconds(11), g.Start);
    }

    [Fact]
    public void Grace_OtherPidWithinGrace_EndsOldAtDeparture_StartsNew()
    {
        var g = new GameSession(); TimeSpan d = default; string? ns = null; g.SessionEnded += (_, b) => d = b; g.SessionStarted += (a, _) => ns = a;
        g.Next(true, 7, Name, T0);
        g.Next(false, 7, Name, T0.AddMinutes(5));
        g.Next(true, 8, Name, T0.AddMinutes(5).AddSeconds(4));
        Assert.Equal(TimeSpan.FromMinutes(5), d); Assert.Equal("Game8", ns); Assert.Equal(T0.AddMinutes(5).AddSeconds(4), g.Start);
    }

    [Fact]
    public void Grace_Reset_EndsAtDeparture()
    {
        var g = new GameSession(); TimeSpan d = default; g.SessionEnded += (_, b) => d = b;
        g.Next(true, 7, Name, T0); g.Next(false, 7, Name, T0.AddMinutes(5));
        g.Reset(T0.AddMinutes(5).AddSeconds(3));
        Assert.Equal(TimeSpan.FromMinutes(5), d);
    }

    [Fact]
    public void Pause_Under10s_NotCounted_ElapsedFrozenThenResumes()
    {
        var g = new GameSession(); TimeSpan d = default; g.SessionEnded += (_, b) => d = b;
        g.Next(true, 7, Name, T0);
        g.Next(true, 7, Name, T0.AddMinutes(10));
        Assert.Equal(TimeSpan.FromMinutes(10), g.Elapsed(T0.AddMinutes(10)));
        g.Next(false, 7, Name, T0.AddMinutes(10).AddSeconds(2)); // alt-tab
        Assert.True(g.Paused);
        Assert.Equal(TimeSpan.FromMinutes(10).Add(TimeSpan.FromSeconds(2)), g.Elapsed(T0.AddMinutes(10).AddSeconds(5))); // заморожено
        g.Next(true, 7, Name, T0.AddMinutes(10).AddSeconds(8)); // вернулись, пауза 6 с
        Assert.False(g.Paused);
        Assert.Equal(TimeSpan.FromMinutes(10).Add(TimeSpan.FromSeconds(2 + 4)), g.Elapsed(T0.AddMinutes(10).AddSeconds(12)));
        g.Reset(T0.AddMinutes(11).AddSeconds(8));
        Assert.Equal(TimeSpan.FromMinutes(11).Add(TimeSpan.FromSeconds(2)), d); // 10:02 до ухода + 60 с после возврата, пауза 6 с не в счёт
    }

    [Fact]
    public void Pause_Over10s_EndsWithoutPause()
    {
        var g = new GameSession(); TimeSpan d = default; g.SessionEnded += (_, b) => d = b;
        g.Next(true, 7, Name, T0);
        g.Next(false, 7, Name, T0.AddMinutes(20));
        g.Next(false, 7, Name, T0.AddMinutes(20).AddSeconds(12));
        Assert.Equal(TimeSpan.FromMinutes(20), d);
    }

    [Fact]
    public void Pause_OtherPid_EndsOldWithoutPause_NewStartsFromZero()
    {
        var g = new GameSession(); TimeSpan d = default; g.SessionEnded += (_, b) => d = b;
        g.Next(true, 7, Name, T0);
        g.Next(false, 7, Name, T0.AddMinutes(20));
        g.Next(true, 8, Name, T0.AddMinutes(20).AddSeconds(5));
        Assert.Equal(TimeSpan.FromMinutes(20), d);
        Assert.Equal(TimeSpan.Zero, g.Elapsed(T0.AddMinutes(20).AddSeconds(5)));
        Assert.Equal(TimeSpan.FromSeconds(30), g.Elapsed(T0.AddMinutes(20).AddSeconds(35)));
    }

    [Fact]
    public void SeveralPauses_AllExcluded()
    {
        var g = new GameSession(); TimeSpan d = default; g.SessionEnded += (_, b) => d = b;
        g.Next(true, 7, Name, T0);
        g.Next(false, 7, Name, T0.AddMinutes(10));                  // играли 10:00
        g.Next(true, 7, Name, T0.AddMinutes(10).AddSeconds(8));     // пауза 8 с
        g.Next(false, 7, Name, T0.AddMinutes(20).AddSeconds(8));    // ещё 10:00 -> 20:00
        g.Next(true, 7, Name, T0.AddMinutes(20).AddSeconds(15));    // пауза 7 с
        Assert.Equal(TimeSpan.FromMinutes(20), g.Elapsed(T0.AddMinutes(20).AddSeconds(15)));
        g.Next(true, 7, Name, T0.AddMinutes(25).AddSeconds(15));    // +5:00 = 25:00
        g.Next(false, 7, Name, T0.AddMinutes(25).AddSeconds(15));
        g.Next(false, 7, Name, T0.AddMinutes(25).AddSeconds(30));
        Assert.Equal(TimeSpan.FromMinutes(25), d);
    }

    [Fact]
    public void PidChange_EndsOld_StartsNew()
    {
        var g = new GameSession(); string? ended = null, started = null;
        g.SessionStarted += (a, _) => started = a; g.SessionEnded += (a, _) => ended = a;
        g.Next(true, 7, Name, T0);
        g.Next(true, 8, Name, T0.AddMinutes(10));
        Assert.Equal("Game7", ended); Assert.Equal("Game8", started);
        Assert.True(g.Active); Assert.Equal(T0.AddMinutes(10), g.Start);
    }

    [Fact]
    public void SamePid_NameResolvedOnce()
    {
        var g = new GameSession(); int calls = 0;
        string? F(int p) { calls++; return "x"; }
        g.Next(true, 7, F, T0); g.Next(true, 7, F, T0.AddSeconds(2)); g.Next(true, 7, F, T0.AddSeconds(4));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void NoName_FallsBackToGame(string? raw)
    {
        var g = new GameSession(); g.Next(true, 7, _ => raw, T0);
        Assert.Equal("Игра", g.Name);
    }

    [Fact]
    public void NameLookupThrows_StillStarts()
    {
        var g = new GameSession(); g.Next(true, 7, _ => throw new InvalidOperationException(), T0);
        Assert.True(g.Active); Assert.Equal("Игра", g.Name);
    }

    [Fact]
    public void ZeroPid_NoSession()
    {
        var g = new GameSession(); g.Next(true, 0, Name, T0);
        Assert.False(g.Active);
    }

    [Fact]
    public void Reset_EndsLongSession_AndElapsedGrows()
    {
        var g = new GameSession(); TimeSpan d = default; g.SessionEnded += (_, b) => d = b;
        g.Next(true, 7, Name, T0);
        Assert.Equal(TimeSpan.FromMinutes(5), g.Elapsed(T0.AddMinutes(5)));
        g.Reset(T0.AddMinutes(5));
        Assert.Equal(TimeSpan.FromMinutes(5), d); Assert.False(g.Active);
        Assert.Equal(TimeSpan.Zero, g.Elapsed(T0.AddMinutes(9)));
    }
}
