using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class ScreenTimeTests
{
    private static readonly DateTime T0 = new(2026, 12, 26, 10, 0, 0);
    private static ScreenTimeTracker New(out ScreenTimeLog log) { log = new ScreenTimeLog(); return new ScreenTimeTracker(log); }
    private static long Sec(ScreenTimeLog l, string app, DateTime day) =>
        l.Top(day, 1, false, 50).FirstOrDefault(r => r.Name == app).Seconds;

    [Fact]
    public void Switch_Credits_Previous_App()
    {
        var t = New(out var log);
        t.Foreground("code", T0, TimeSpan.Zero, false, false);
        t.Foreground("chrome", T0.AddMinutes(3), TimeSpan.Zero, false, false);
        Assert.Equal(180, Sec(log, "code", T0));
        Assert.Equal(0, Sec(log, "chrome", T0));
    }

    [Fact]
    public void Idle_Over_Limit_Is_Not_Counted()
    {
        var t = New(out var log);
        t.Foreground("code", T0, TimeSpan.Zero, false, false);
        // 30 минут спереди, последний ввод был сразу: засчитываем не больше пяти минут
        t.Foreground("chrome", T0.AddMinutes(30), TimeSpan.FromMinutes(30), false, false);
        Assert.Equal(300, Sec(log, "code", T0));
    }

    [Fact]
    public void Idle_Counts_Input_Made_During_Interval()
    {
        var t = New(out var log);
        t.Foreground("code", T0, TimeSpan.Zero, false, false);
        // ввод был за 2 мин до смены: 28 мин работы + 5 мин льготы после последнего ввода = 33 > 30, значит все 30
        t.Foreground("chrome", T0.AddMinutes(30), TimeSpan.FromMinutes(2), false, false);
        Assert.Equal(1800, Sec(log, "code", T0));
    }

    [Fact]
    public void Player_Counts_Without_Input()
    {
        var t = New(out var log);
        t.Foreground("vlc", T0, TimeSpan.Zero, false, false);
        t.Foreground("code", T0.AddMinutes(40), TimeSpan.FromMinutes(40), true, false);
        Assert.Equal(2400, Sec(log, "vlc", T0));
    }

    [Fact]
    public void Pause_Stops_Counting_Until_Resume()
    {
        var t = New(out var log);
        t.Foreground("code", T0, TimeSpan.Zero, false, false);
        t.Pause(T0.AddMinutes(2), TimeSpan.Zero, false);
        t.Resume("code", T0.AddHours(3), false);
        t.Foreground("chrome", T0.AddHours(3).AddMinutes(1), TimeSpan.Zero, false, false);
        Assert.Equal(180, Sec(log, "code", T0));
    }

    [Fact]
    public void Idle_Then_Click_Counts_Only_Until_Idle_Limit()
    {
        // окно A, 380 с без ввода (проверка на 300-й секунде видит простой), потом клик (idle 3 с) и смена окна
        var t = New(out var log);
        t.Foreground("A", T0, TimeSpan.Zero, false, false);
        Assert.False(t.Sample(T0.AddSeconds(300), TimeSpan.FromSeconds(300), false)); // простой найден
        t.Foreground("B", T0.AddSeconds(380), TimeSpan.FromSeconds(3), false, false);
        Assert.Equal(303, Sec(log, "A", T0)); // 300 с до конца льготы + 3 с от нового ввода
    }

    [Fact]
    public void Active_User_Keeps_Sampling_And_Is_Counted_Fully()
    {
        var t = New(out var log);
        t.Foreground("A", T0, TimeSpan.Zero, false, false);
        Assert.True(t.Sample(T0.AddMinutes(5), TimeSpan.FromSeconds(10), false));
        Assert.True(t.Sample(T0.AddMinutes(10), TimeSpan.FromSeconds(20), false));
        t.Foreground("B", T0.AddMinutes(12), TimeSpan.FromSeconds(1), false, false);
        Assert.Equal(720, Sec(log, "A", T0));
    }

    [Fact]
    public void Player_Without_Input_Is_Counted_Fully_Across_Samples()
    {
        var t = New(out var log);
        t.Foreground("vlc", T0, TimeSpan.Zero, true, false);
        Assert.True(t.Sample(T0.AddMinutes(5), TimeSpan.FromMinutes(5), true));
        Assert.True(t.Sample(T0.AddMinutes(10), TimeSpan.FromMinutes(10), true));
        t.Foreground("code", T0.AddMinutes(45), TimeSpan.FromSeconds(2), true, false);
        Assert.Equal(2700, Sec(log, "vlc", T0));
    }

    [Fact]
    public void Idle_Found_By_Sample_Counts_From_Last_Input_Not_From_Start()
    {
        var t = New(out var log);
        t.Foreground("A", T0, TimeSpan.Zero, false, false);
        // ввод был на 4-й минуте, проверка на 10-й видит простой 6 мин: засчитано 4 + 5 = 9 мин
        Assert.False(t.Sample(T0.AddMinutes(10), TimeSpan.FromMinutes(6), false));
        t.Pause(T0.AddMinutes(30), TimeSpan.FromMinutes(26), false);
        Assert.Equal(540, Sec(log, "A", T0));
    }

    [Fact]
    public void Sample_Does_Nothing_Without_Window_Or_For_Game_Or_After_Cap()
    {
        var t = New(out _);
        Assert.False(t.Sample(T0, TimeSpan.FromHours(1), false)); // нет окна
        t.Foreground("g", T0, TimeSpan.Zero, false, true);
        Assert.False(t.Sample(T0.AddMinutes(5), TimeSpan.FromHours(1), false)); // игра считается сессией
    }


    [Fact]
    public void Cap_Is_Reset_By_Checkpoint_And_Not_Moved_By_Second_Sample()
    {
        var t = New(out var log);
        t.Foreground("A", T0, TimeSpan.Zero, false, false);
        Assert.False(t.Sample(T0.AddMinutes(6), TimeSpan.FromMinutes(6), false));   // кеп на 5-й минуте
        Assert.False(t.Sample(T0.AddMinutes(20), TimeSpan.FromMinutes(1), false));  // повторная проверка кеп не двигает
        t.Checkpoint(T0.AddMinutes(21), TimeSpan.FromMinutes(21), false);
        Assert.Equal(300, Sec(log, "A", T0));
        t.Foreground("B", T0.AddMinutes(23), TimeSpan.FromSeconds(1), false, false); // новый отрезок без кепа
        Assert.Equal(300 + 120, Sec(log, "A", T0));
    }

    [Fact]
    public void Midnight_Splits_Between_Days()
    {
        var t = New(out var log);
        var start = new DateTime(2026, 12, 26, 23, 50, 0);
        t.Foreground("code", start, TimeSpan.Zero, false, false);
        t.Foreground("chrome", start.AddMinutes(20), TimeSpan.Zero, false, false);
        Assert.Equal(600, Sec(log, "code", start));
        Assert.Equal(600, Sec(log, "code", start.AddDays(1)));
    }

    [Fact]
    public void Game_Window_Is_Not_Counted_By_Hook_But_By_Session()
    {
        var t = New(out var log);
        t.Foreground("game", T0, TimeSpan.Zero, false, true);
        t.Foreground("code", T0.AddHours(1), TimeSpan.Zero, false, false);
        Assert.Equal(0, Sec(log, "game", T0));              // без двойного счёта
        t.GameEnded("Game", TimeSpan.FromMinutes(55), T0.AddHours(1));
        var g = log.Top(T0, 1, true, 5);
        Assert.Equal(new ScreenTimeRow("Game", 3300), g.Single());
        Assert.Empty(log.Top(T0, 1, false, 5));
    }

    [Fact]
    public void MarkGame_Credits_Lead_In_As_App_Then_Stops_Counting()
    {
        var t = New(out var log);
        t.Foreground("game", T0, TimeSpan.Zero, false, false);
        t.MarkGame(T0.AddMinutes(1), TimeSpan.Zero, false);
        t.Foreground("code", T0.AddMinutes(61), TimeSpan.Zero, false, false);
        Assert.Equal(60, Sec(log, "game", T0));
    }

    [Fact]
    public void Interval_Is_Capped()
    {
        var t = New(out var log);
        t.Foreground("vlc", T0, TimeSpan.Zero, false, false);
        t.Foreground("code", T0.AddDays(2), TimeSpan.Zero, true, false);
        Assert.Equal(12 * 3600, log.Total(T0, 3));
    }

    [Fact]
    public void Retention_Drops_Old_Days()
    {
        var log = new ScreenTimeLog();
        log.Add(ScreenTimeLog.DayKey(T0.AddDays(-30)), "old", 100, false);
        log.Add(ScreenTimeLog.DayKey(T0.AddDays(-29)), "edge", 100, false);
        Assert.True(log.Prune(T0));
        Assert.DoesNotContain("old", log.ToJson());
        Assert.Contains("edge", log.ToJson());
    }

    [Fact]
    public void Top_Week_Sums_And_Sorts()
    {
        var log = new ScreenTimeLog();
        log.Add(ScreenTimeLog.DayKey(T0), "a", 100, false);
        log.Add(ScreenTimeLog.DayKey(T0.AddDays(-3)), "a", 100, false);
        log.Add(ScreenTimeLog.DayKey(T0.AddDays(-3)), "b", 150, false);
        log.Add(ScreenTimeLog.DayKey(T0.AddDays(-9)), "c", 999, false);
        var week = log.Top(T0, 7, false, 5);
        Assert.Equal(new[] { "a", "b" }, week.Select(r => r.Name));
        Assert.Equal(200, week[0].Seconds);
        Assert.Equal(100, log.Top(T0, 1, false, 5).Single().Seconds);
        Assert.Single(log.Top(T0, 7, false, 1));
    }

    [Fact]
    public void Clear_Empties()
    {
        var log = new ScreenTimeLog();
        log.Add(ScreenTimeLog.DayKey(T0), "a", 10, false);
        log.Clear();
        Assert.True(log.IsEmpty);
    }

    [Fact]
    public void Day_Cannot_Exceed_24h_And_Names_Are_Bounded()
    {
        var log = new ScreenTimeLog();
        var d = ScreenTimeLog.DayKey(T0);
        log.Add(d, "a", 80000, false);
        log.Add(d, "b", 80000, false);
        Assert.Equal(86400, log.Total(T0, 1));
        var l2 = new ScreenTimeLog();
        for (int i = 0; i < 300; i++) l2.Add(d, "app" + i, 1, false);
        Assert.True(l2.Top(T0, 1, false, 1000).Count <= ScreenTimeLog.MaxNamesPerDay + 1);
        Assert.Equal(300, l2.Total(T0, 1));
    }

    [Fact]
    public void Name_Is_Cleaned()
    {
        var log = new ScreenTimeLog();
        log.Add(ScreenTimeLog.DayKey(T0), "bad\r\nname" + new string('x', 200), 5, false);
        var n = log.Top(T0, 1, false, 1).Single().Name;
        Assert.DoesNotContain('\n', n);
        Assert.True(n.Length <= ScreenTimeLog.MaxNameLength);
        log.Add(ScreenTimeLog.DayKey(T0), "  ", 5, false);
        Assert.Equal(ScreenTimeLog.OtherName, log.Top(T0, 1, false, 5).Single(r => r.Seconds == 5 && r.Name == ScreenTimeLog.OtherName).Name);
    }

    [Fact]
    public void Name_Drops_Format_Chars_And_Keeps_Surrogate_Pairs()
    {
        var log = new ScreenTimeLog();
        var d = ScreenTimeLog.DayKey(T0);
        log.Add(d, "ev\u202Eil\u200B\u2066x", 5, false);
        Assert.Equal("evilx", log.Top(T0, 1, false, 1).Single().Name);
        var l2 = new ScreenTimeLog();
        l2.Add(d, new string('a', 63) + "\U0001F600", 5, false); // пара не влезает — выбрасывается целиком, не рвётся
        var n = l2.Top(T0, 1, false, 1).Single().Name;
        Assert.Equal(new string('a', 63), n);
        var l3 = new ScreenTimeLog();
        l3.Add(d, "\u202E\u200B", 5, false);
        Assert.Equal(ScreenTimeLog.OtherName, l3.Top(T0, 1, false, 1).Single().Name);
    }

    [Fact]
    public void Json_RoundTrip_And_Garbage_Is_Empty()
    {
        var log = new ScreenTimeLog();
        log.Add(ScreenTimeLog.DayKey(T0), "a", 42, false);
        log.Add(ScreenTimeLog.DayKey(T0), "g", 7, true);
        var back = ScreenTimeLog.FromJson(log.ToJson());
        Assert.Equal(42, back.Top(T0, 1, false, 5).Single().Seconds);
        Assert.Equal(7, back.Top(T0, 1, true, 5).Single().Seconds);
        Assert.True(ScreenTimeLog.FromJson("{not json").IsEmpty);
        Assert.True(ScreenTimeLog.FromJson(null).IsEmpty);
        Assert.True(ScreenTimeLog.FromJson("{\"zzz\":{\"Apps\":{\"a\":5}},\"2026-12-26\":null}").IsEmpty);
        Assert.True(ScreenTimeLog.FromJson(log.ToJson() + new string(' ', ScreenTimeLog.MaxFileBytes)).IsEmpty);
        Assert.False(ScreenTimeLog.FromJson(log.ToJson()).IsEmpty);
    }

    [Fact]
    public void Idle_Before_Interval_Gives_Nothing()
    {
        var t = New(out var log);
        t.Foreground("popup", T0, TimeSpan.Zero, false, false);
        t.Foreground("code", T0.AddMinutes(10), TimeSpan.FromHours(1), false, false);
        Assert.True(log.IsEmpty);
    }

    [Fact]
    public void Negative_Values_Ignored()
    {
        var log = new ScreenTimeLog();
        log.Add(ScreenTimeLog.DayKey(T0), "a", -50, false);
        Assert.True(log.IsEmpty);
    }
}

public class ScreenTimePlayersTests
{
    [Theory]
    [InlineData("chrome", "chrome.exe", true)]
    [InlineData("Spotify", "Spotify.exe", true)]
    [InlineData("vlc", "VLC.EXE", true)]
    [InlineData("ZuneMusic", "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", true)]
    [InlineData("chrome.exe", "chrome", true)]
    [InlineData("code", "chrome.exe", false)]
    [InlineData("", "chrome.exe", false)]
    [InlineData("chrome", null, false)]
    [InlineData("a", "banana.exe", false)]
    public void Matches_Player_App(string exe, string? appId, bool expected) =>
        Assert.Equal(expected, ScreenTimePlayers.Matches(exe, appId));
}

public class ScreenTimeWiringTests
{
    private static string Src(string rel, [CallerFilePath] string here = "") => File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", rel)));

    [Fact]
    public void App_Wires_Sessions_Settings_And_Dispose()
    {
        var app = Src("App.xaml.cs");
        Assert.Contains("WireScreenTime();", app);
        Assert.Contains("Session.SessionStarted += (_, _) => ScreenTime.OnGameStarted();", app);
        Assert.Contains("Session.SessionEnded += (name, played) => ScreenTime.OnGameEnded(name, played);", app);
        Assert.Contains("ScreenTime.SetEnabled(Settings.ScreenTimeEnabled);", app);
        Assert.Contains("ScreenTime?.Dispose();", app);
        Assert.Contains("ScreenTimePlayers.Matches(exe, m.AppId)", app);
        Assert.Contains("Sessions.ToArray()", app); // снимок, не перебор живого списка
        Assert.Contains("!force && _isPlayer(", Src("Services/ScreenTimeService.cs")); // на блокировке/сне SMTC не трогаем (поток SystemEvents)
    }

    [Fact]
    public void Service_Has_No_Timers_And_One_Hook()
    {
        var svc = Src("Services/ScreenTimeService.cs");
        Assert.Equal(1, svc.Split("new System.Threading.Timer(").Length - 1); // один одноразовый таймер простоя (TV-139 idle)
        Assert.DoesNotContain("new Timer(", svc);
        Assert.DoesNotContain("Timeout.Infinite, ", svc);
        Assert.Contains("ScreenTimeTracker.IdleLimit, System.Threading.Timeout.InfiniteTimeSpan", svc); // период — никогда: одноразовый
        Assert.DoesNotContain("DispatcherTimer", svc);
        Assert.DoesNotContain("Task.Delay", svc);
        Assert.DoesNotContain("new Thread", svc);
        Assert.Equal(1, svc.Split("SetWinEventHook(").Length - 1);
        Assert.DoesNotContain("GetWindowText", svc); // заголовки окон не читаются
    }

    [Fact]
    public void Enabled_By_Default()
    {
        Assert.True(new DynamicIsland.Core.AppSettings().ScreenTimeEnabled);
    }
}
