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
        Assert.Contains("Session.Next(gameHidden, p.Pid, Interop.FullscreenState.GameName, DateTime.UtcNow, Interop.GameProcess.IsAlive", app);
        Assert.Contains("bool gameHidden = hide && Interop.GameDetector.IsGame(p.State, p.Pid);", app); // TV-111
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

    private static bool Dead(int pid, System.TimeSpan paused) => false;
    private static bool Live(int pid, System.TimeSpan paused) => true;

    [Fact]
    public void LeavingFocus_Pauses_SessionStaysActive_NoEnd()
    {
        var g = new GameSession(); int ended = 0; g.SessionEnded += (_, _) => ended++;
        g.Next(true, 7, Name, T0, Live);
        g.Next(false, 7, Name, T0.AddMinutes(30), Live);
        g.Next(false, 7, Name, T0.AddHours(5), Live); // сколько угодно не в фокусе
        Assert.True(g.Active); Assert.True(g.Paused); Assert.Equal(0, ended);
        Assert.Equal(TimeSpan.FromMinutes(30), g.Elapsed(T0.AddHours(9)));
    }

    [Fact]
    public void ProcessExit_WhilePaused_EndsWithElapsedWithoutPause()
    {
        var g = new GameSession(); string? n = null; TimeSpan d = default;
        g.SessionEnded += (a, b) => { n = a; d = b; };
        g.Next(true, 7, Name, T0, Live);
        g.Next(false, 7, Name, T0.AddMinutes(45), Live);
        g.Next(false, 7, Name, T0.AddMinutes(90), Dead);
        Assert.False(g.Active); Assert.Equal("Game7", n); Assert.Equal(TimeSpan.FromMinutes(45), d);
    }

    [Fact]
    public void ProcessExit_InFocus_EndsAtNextTickWhenWindowGone()
    {
        var g = new GameSession(); TimeSpan d = default; g.SessionEnded += (_, b) => d = b;
        g.Next(true, 7, Name, T0, Live);
        g.Next(true, 7, Name, T0.AddMinutes(20), Live);
        g.Next(false, 7, Name, T0.AddMinutes(20).AddSeconds(2), Dead); // окно исчезло, процесса нет
        Assert.False(g.Active); Assert.Equal(TimeSpan.FromMinutes(20).Add(TimeSpan.FromSeconds(2)), d);
    }

    [Fact]
    public void Alive_NotAskedWhileInFocus()
    {
        var g = new GameSession(); int asked = 0;
        g.Next(true, 7, Name, T0, (_, _) => { asked++; return true; });
        g.Next(true, 7, Name, T0.AddSeconds(2), (_, _) => { asked++; return true; });
        Assert.Equal(0, asked);
        g.Next(false, 7, Name, T0.AddSeconds(4), (_, _) => { asked++; return true; });
        Assert.Equal(1, asked);
    }

    [Fact]
    public void AliveThrows_TreatedAlive()
    {
        var g = new GameSession(); g.Next(true, 7, Name, T0);
        g.Next(false, 7, Name, T0.AddMinutes(2), (_, _) => throw new InvalidOperationException());
        Assert.True(g.Active);
    }

    [Fact]
    public void Short_UnderMinute_NotReported()
    {
        var g = new GameSession(); int ended = 0; g.SessionEnded += (_, _) => ended++;
        g.Next(true, 7, Name, T0);
        g.Next(false, 7, Name, T0.AddSeconds(59), Dead);
        Assert.Equal(0, ended);
        g.Next(true, 7, Name, T0.AddSeconds(100));
        g.Next(false, 7, Name, T0.AddSeconds(160), Dead);
        Assert.Equal(1, ended); // ровно минута — считается
    }

    [Fact]
    public void ReturnToSameGame_ContinuesSession_ElapsedWithoutPause()
    {
        var g = new GameSession(); int started = 0, ended = 0;
        g.SessionStarted += (_, _) => started++; g.SessionEnded += (_, _) => ended++;
        g.Next(true, 7, Name, T0, Live);
        g.Next(false, 7, Name, T0.AddMinutes(10), Live);
        g.Next(true, 7, Name, T0.AddMinutes(10).AddHours(1), Live); // час в паузе
        Assert.True(g.Active); Assert.False(g.Paused); Assert.Equal(1, started); Assert.Equal(0, ended);
        Assert.Equal(TimeSpan.FromMinutes(10), g.Elapsed(T0.AddMinutes(10).AddHours(1)));
        Assert.Equal(TimeSpan.FromMinutes(15), g.Elapsed(T0.AddMinutes(15).AddHours(1)));
    }

    [Fact]
    public void SeveralPauses_AllExcluded_EndOnExit()
    {
        var g = new GameSession(); TimeSpan d = default; g.SessionEnded += (_, b) => d = b;
        g.Next(true, 7, Name, T0, Live);
        g.Next(false, 7, Name, T0.AddMinutes(10), Live);               // 10:00
        g.Next(true, 7, Name, T0.AddMinutes(10).AddMinutes(30), Live); // пауза 30 мин
        g.Next(false, 7, Name, T0.AddMinutes(50), Live);               // ещё 10:00 -> 20:00
        g.Next(true, 7, Name, T0.AddMinutes(50).AddSeconds(15), Live); // пауза 15 с
        Assert.Equal(TimeSpan.FromMinutes(20), g.Elapsed(T0.AddMinutes(50).AddSeconds(15)));
        g.Next(true, 7, Name, T0.AddMinutes(55).AddSeconds(15), Live); // +5 мин
        g.Next(false, 7, Name, T0.AddMinutes(55).AddSeconds(15), Live);
        g.Next(false, 7, Name, T0.AddHours(3), Dead);
        Assert.Equal(TimeSpan.FromMinutes(25), d);
    }

    [Fact]
    public void OtherFullscreenPid_WhilePaused_ReplacesOld_OldClosedWithItsElapsed()
    {
        var g = new GameSession(); TimeSpan d = default; string? ended = null, started = null;
        g.SessionEnded += (a, b) => { ended = a; d = b; }; g.SessionStarted += (a, _) => started = a;
        g.Next(true, 7, Name, T0, Live);
        g.Next(false, 7, Name, T0.AddMinutes(20), Live);
        g.Next(true, 8, Name, T0.AddMinutes(20).AddSeconds(5), Live);
        Assert.Equal("Game7", ended); Assert.Equal(TimeSpan.FromMinutes(20), d); Assert.Equal("Game8", started);
        Assert.Equal(TimeSpan.Zero, g.Elapsed(T0.AddMinutes(20).AddSeconds(5)));
        Assert.Equal(TimeSpan.FromSeconds(30), g.Elapsed(T0.AddMinutes(20).AddSeconds(35)));
    }

    [Fact]
    public void Reset_WhilePaused_EndsAtDeparture()
    {
        var g = new GameSession(); TimeSpan d = default; g.SessionEnded += (_, b) => d = b;
        g.Next(true, 7, Name, T0, Live); g.Next(false, 7, Name, T0.AddMinutes(5), Live);
        g.Reset(T0.AddHours(2));
        Assert.Equal(TimeSpan.FromMinutes(5), d);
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

    [Fact]
    public void Closed_FiresOnEveryEnd_EvenShort_AndPidExposed()
    {
        var g = new GameSession(); int closed = 0, ended = 0; g.Closed += () => closed++; g.SessionEnded += (_, _) => ended++;
        g.Next(true, 7, Name, T0); Assert.Equal(7, g.Pid);
        g.Next(false, 7, Name, T0.AddSeconds(20), Dead);   // короткая — SessionEnded нет
        Assert.Equal(1, closed); Assert.Equal(0, ended); Assert.Equal(0, g.Pid);
        g.Next(true, 8, Name, T0.AddMinutes(1)); g.Reset(T0.AddMinutes(5));
        Assert.Equal(2, closed); Assert.Equal(1, ended);
    }

    [Fact]
    public void Closed_OnReplaceByOtherPid_BeforeNewStart()
    {
        var g = new GameSession(); var order = new System.Collections.Generic.List<string>();
        g.Closed += () => order.Add("closed"); g.SessionStarted += (_, _) => order.Add("started" + g.Pid);
        g.Next(true, 7, Name, T0); g.Next(true, 8, Name, T0.AddMinutes(2));
        Assert.Equal(new[] { "started7", "closed", "started8" }, order);
    }

    [Fact]
    public void Closed_HandlerThrows_SessionStillClosed()
    {
        var g = new GameSession(); g.Closed += () => throw new System.InvalidOperationException();
        g.Next(true, 7, Name, T0); g.Reset(T0.AddMinutes(3));
        Assert.False(g.Active);
    }

    private static System.Diagnostics.Process Spawn() =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping", "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;

    private static readonly System.TimeSpan Short = System.TimeSpan.FromSeconds(30);
    private static readonly System.TimeSpan Long = System.TimeSpan.FromHours(2);

    [Fact]
    public void GameProcess_Handle_AliveThenDead_UsesWaitNotExitCode()
    {
        using var p = Spawn();
        try
        {
            DynamicIsland.Interop.GameProcess.Open(p.Id);
            Assert.True(DynamicIsland.Interop.GameProcess.HasHandle);
            Assert.True(DynamicIsland.Interop.GameProcess.IsAlive(p.Id, Short));
            Assert.True(DynamicIsland.Interop.GameProcess.IsAlive(p.Id, Long)); // с хэндлом предел паузы не нужен
            p.Kill(); p.WaitForExit();
            Assert.False(DynamicIsland.Interop.GameProcess.IsAlive(p.Id, Short)); // хэндл держит именно этот процесс
            Assert.True(DynamicIsland.Interop.GameProcess.IsAlive(p.Id + 100000, Short)); // чужой pid хэндлом не проверяем
            var h = DynamicIsland.Interop.GameProcess.Current!;
            DynamicIsland.Interop.GameProcess.Close();
            Assert.True(h.IsClosed); // хэндл освобождён, не утёк
            Assert.False(DynamicIsland.Interop.GameProcess.HasHandle);
        }
        finally { DynamicIsland.Interop.GameProcess.Close(); try { if (!p.HasExited) p.Kill(); } catch { } }
        var src = File.ReadAllText(RepoFile("Interop/GameProcess.cs"));
        Assert.Contains("WaitForSingleObject(h, 0) == WAIT_TIMEOUT", src);
    }

    [Fact]
    public void GameProcess_NoHandle_PidExists_Alive_UntilBlindLimit()
    {
        DynamicIsland.Interop.GameProcess.Close();
        int me = System.Environment.ProcessId;
        Assert.True(DynamicIsland.Interop.GameProcess.IsAlive(me, Short));
        Assert.True(DynamicIsland.Interop.GameProcess.IsAlive(me, DynamicIsland.Interop.GameProcess.BlindPauseLimit));
        Assert.False(DynamicIsland.Interop.GameProcess.IsAlive(me, DynamicIsland.Interop.GameProcess.BlindPauseLimit + System.TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void GameProcess_NoHandle_PidGone_Dead()
    {
        using var p = Spawn(); int id = p.Id;
        p.Kill(); p.WaitForExit(); // объект Process держит хэндл: pid ещё открывается, но игры уже нет
        DynamicIsland.Interop.GameProcess.Close();
        Assert.False(DynamicIsland.Interop.GameProcess.IsAlive(id, Short));
        Assert.False(DynamicIsland.Interop.GameProcess.IsAlive(int.MaxValue - 5, Short)); // такого pid нет
    }

    [Fact]
    public void Session_PassesPauseDurationToAliveCheck()
    {
        var g = new GameSession(); System.TimeSpan seen = default;
        g.Next(true, 7, Name, T0);
        g.Next(false, 7, Name, T0.AddMinutes(10), (_, d) => { seen = d; return true; });
        Assert.Equal(System.TimeSpan.Zero, seen);
        g.Next(false, 7, Name, T0.AddMinutes(10).AddSeconds(42), (_, d) => { seen = d; return true; });
        Assert.Equal(System.TimeSpan.FromSeconds(42), seen);
    }

    [Fact]
    public void PausedChanged_FiresOnPause_AndOnReturn_NotOnEveryTick()
    {
        var g = new GameSession(); var log = new System.Collections.Generic.List<bool>();
        g.PausedChanged += p => log.Add(p);
        g.Next(true, 7, Name, T0, Live);
        Assert.Empty(log);
        g.Next(false, 7, Name, T0.AddMinutes(5), Live); g.Next(false, 7, Name, T0.AddMinutes(5).AddSeconds(2), Live); // тик на паузе — без события
        Assert.Equal(new[] { true }, log);
        g.Next(true, 7, Name, T0.AddMinutes(6), Live); g.Next(true, 7, Name, T0.AddMinutes(6).AddSeconds(2), Live);
        Assert.Equal(new[] { true, false }, log);
        Assert.False(g.Paused);
    }

    [Fact]
    public void PausedChanged_SessionEndsWhilePaused_FalseBeforeClosed()
    {
        var g = new GameSession(); var order = new System.Collections.Generic.List<string>();
        g.PausedChanged += p => order.Add("paused" + p); g.Closed += () => order.Add("closed");
        g.Next(true, 7, Name, T0, Live); g.Next(false, 7, Name, T0.AddMinutes(5), Live);
        g.Next(false, 7, Name, T0.AddMinutes(9), Dead);
        Assert.Equal(new[] { "pausedTrue", "pausedFalse", "closed" }, order);
    }

    [Fact]
    public void PausedChanged_ReplacedByOtherPidWhilePaused_FalseThenNewSessionNotPaused()
    {
        var g = new GameSession(); var log = new System.Collections.Generic.List<bool>(); g.PausedChanged += p => log.Add(p);
        g.Next(true, 7, Name, T0, Live); g.Next(false, 7, Name, T0.AddMinutes(5), Live);
        g.Next(true, 8, Name, T0.AddMinutes(6), Live);
        Assert.Equal(new[] { true, false }, log); Assert.False(g.Paused); Assert.True(g.Active);
    }

    [Fact]
    public void PausedChanged_EndNotPaused_NoEvent_AndHandlerThrowsIsHarmless()
    {
        var g = new GameSession(); int fired = 0; g.PausedChanged += _ => { fired++; throw new System.InvalidOperationException(); };
        g.Next(true, 7, Name, T0, Live); g.Reset(T0.AddMinutes(3)); // закрыли в фокусе
        Assert.Equal(0, fired); Assert.False(g.Active);
        g.Next(true, 7, Name, T0.AddMinutes(4), Live); g.Next(false, 7, Name, T0.AddMinutes(5), Live); // обработчик бросает на паузе
        Assert.Equal(1, fired); Assert.True(g.Paused);
    }

    [Fact]
    public void Wiring_NoEnumeration_ClosedWired()
    {
        var src = File.ReadAllText(RepoFile("Interop/GameProcess.cs"));
        Assert.DoesNotContain("GetProcessById", src);
        Assert.DoesNotContain("GetProcesses", src);
        var app = File.ReadAllText(RepoFile("App.xaml.cs"));
        Assert.Contains("Session.Closed += Interop.GameProcess.Close;", app);
        Assert.Contains("WireSession();", app);
    }
}

public class Tv97GameTextTests
{
    [Theory]
    [InlineData(0, "0 мин")]
    [InlineData(45, "45 мин")]
    [InlineData(60, "1 ч")]
    [InlineData(80, "1 ч 20 мин")]
    [InlineData(135, "2 ч 15 мин")]
    public void Duration(int min, string expected) =>
        Assert.Equal(expected, DynamicIsland.Core.GameText.Duration(TimeSpan.FromMinutes(min)));

    [Fact] public void DurationNegativeIsZero() => Assert.Equal("0 мин", DynamicIsland.Core.GameText.Duration(TimeSpan.FromMinutes(-5)));
    [Fact] public void EmptyNameIsGame() => Assert.Equal("Игра — 1 ч 20 мин", DynamicIsland.Core.GameText.Final("  ", TimeSpan.FromMinutes(80)));
    [Fact] public void LongNameTrimmed()
    {
        var s = DynamicIsland.Core.GameText.ShortName("Cyberpunk 2077 Phantom Liberty");
        Assert.Equal(DynamicIsland.Core.GameText.MaxName, s.Length);
        Assert.EndsWith("…", s);
    }
    [Fact] public void Live() => Assert.Equal("Hades · 5 мин", DynamicIsland.Core.GameText.Live("Hades", TimeSpan.FromMinutes(5)));
    [Fact] public void NameControlCharsRemoved() => Assert.Equal("Ha des", DynamicIsland.Core.GameText.ShortName("Ha\r\ndes"));
    [Fact] public void NameOnlyControlIsGame() => Assert.Equal("Игра", DynamicIsland.Core.GameText.ShortName("\u0001\u0002"));
    [Fact] public void RtlOverrideRemoved() => Assert.Equal("Hades", DynamicIsland.Core.GameText.ShortName("\u202EHa\u2066des\u200F"));
    [Fact] public void EmojiAtBoundaryNotSplit()
    {
        var s = DynamicIsland.Core.GameText.ShortName(new string('a', 12) + "😀😀😀");
        Assert.Equal(new string('a', 12) + "😀…", s);
        Assert.DoesNotContain('\uFFFD', s);
        foreach (var ch in s) Assert.False(char.IsLowSurrogate(ch) && s.IndexOf(ch) == 0);
    }
    [Fact] public void ExactlyMaxNotTrimmed() => Assert.Equal(new string('a', 14), DynamicIsland.Core.GameText.ShortName(new string('a', 14)));

    private static string Src(params string[] parts) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", Path.Combine(parts))));
    private static string Here([CallerFilePath] string p = "") => p;

    [Fact]
    public void Game_PauseUsesIconFontGlyph_NotEmojiText()
    {
        var cs = Src("UI", "IslandWindow.Game.cs");
        Assert.Contains("\"\\uE769\"", cs);
        Assert.Contains("Segoe Fluent Icons, Segoe MDL2 Assets", cs);
        Assert.DoesNotContain("⏸", cs);
        Assert.DoesNotContain("⏸", File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "Core", "GameText.cs"))));
    }

    [Fact]
    public void Game_PauseFontIsCachedNotRecreated()
    {
        var cs = Src("UI", "IslandWindow.Game.cs");
        Assert.Contains("static readonly System.Windows.Media.FontFamily PauseFont", cs);
        Assert.DoesNotContain("new System.Windows.Media.FontFamily", cs.Substring(cs.IndexOf("private void UpdateGameText")));
    }

    [Fact]
    public void Game_ClosedEventRefreshesLine()
    {
        var cs = Src("UI", "IslandWindow.Game.cs");
        Assert.Contains("game.Closed += () => Dispatcher.BeginInvoke(new Action(UpdateGameText))", cs);
    }

    [Fact]
    public void Game_PausedChangedRefreshesLine()
    {
        var cs = Src("UI", "IslandWindow.Game.cs");
        Assert.Contains("game.PausedChanged += _ => Dispatcher.BeginInvoke(new Action(UpdateGameText))", cs);
    }

    [Fact]
    public void Game_LineBeatsUnreadCount()
    {
        var cs = Src("UI", "IslandWindow.Game.cs");
        var body = cs.Substring(cs.IndexOf("private void UpdateGameText"));
        // условие показа строки не зависит от числа уведомлений, а счётчик прячется, пока строка видна
        Assert.DoesNotContain("_notifService?.Count ?? 0) == 0", body.Split("bool show")[0]);
        Assert.Contains("CompactBadge.Visibility = unread > 0 && !show", body);
        Assert.Contains("CompactLoad.Visibility = show || unread > 0", body);
    }
}
