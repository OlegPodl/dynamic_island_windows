using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>во время рабочей фазы Pomodoro уведомления других приложений не всплывают, копится счётчик; после фазы — одна сводка.</summary>
public class Tv101Tests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    // ---------- условие ----------

    [Theory]
    [InlineData(true, PomodoroState.Running, PomodoroPhase.Work, true)]
    [InlineData(true, PomodoroState.Running, PomodoroPhase.Break, false)]
    [InlineData(true, PomodoroState.Paused, PomodoroPhase.Work, false)]
    [InlineData(true, PomodoroState.Idle, PomodoroPhase.Work, false)]
    [InlineData(false, PomodoroState.Running, PomodoroPhase.Work, false)]
    public void IsActive_OnlyRunningWorkWithSetting(bool setting, PomodoroState st, PomodoroPhase ph, bool expect) =>
        Assert.Equal(expect, PomodoroQuiet.IsActive(setting, st, ph));

    [Fact]
    public void Setting_DefaultOn_OldFileGetsIt_ExplicitOffKept()
    {
        Assert.True(new AppSettings().PomodoroQuiet);
        Assert.True(AppSettings.FromJson("{\"NotificationSeconds\":7}").PomodoroQuiet);
        Assert.False(AppSettings.FromJson("{\"PomodoroQuiet\":false}").PomodoroQuiet);
    }

    // ---------- счёт и сводка ----------

    [Fact]
    public void NotActive_NothingRecorded_ShowAsUsual()
    {
        var q = new PomodoroQuiet();
        Assert.False(q.TryRecord("tg", "Telegram"));
        Assert.Equal(0, q.Count);
    }

    [Fact]
    public void Active_Records_AndSuppresses()
    {
        var q = new PomodoroQuiet(); Assert.Null(q.Update(true));
        Assert.True(q.TryRecord("tg", "Telegram")); Assert.True(q.TryRecord("tg", "Telegram")); Assert.True(q.TryRecord("mail", "Почта"));
        Assert.Equal(3, q.Count);
    }

    [Fact]
    public void WorkEnds_OneSummary_ThenReset()
    {
        var q = new PomodoroQuiet(); q.Update(true);
        for (int i = 0; i < 3; i++) q.TryRecord("tg", "Telegram");
        q.TryRecord("mail", "Почта"); q.TryRecord("mail", "Почта");
        var s = q.Update(false);
        Assert.NotNull(s);
        Assert.Equal("Пока шёл фокус: 5 уведомлений", s!.Value.Title);
        Assert.Equal("Telegram ×3, Почта ×2", s.Value.Body);
        Assert.Equal(0, q.Count);
        Assert.Null(q.Update(false));            // повторно — ничего
        q.Update(true); Assert.Null(q.Update(false)); // пустая сессия — без сводки
    }

    [Fact]
    public void NoCounts_NoSummary() { var q = new PomodoroQuiet(); q.Update(true); Assert.Null(q.Update(false)); }

    [Fact]
    public void Update_SameState_Idempotent_NoDoubleSummary()
    {
        var q = new PomodoroQuiet(); q.Update(true); q.TryRecord("a", "A");
        Assert.Null(q.Update(true));
        Assert.NotNull(q.Update(false)); Assert.Null(q.Update(false));
    }

    [Fact]
    public void Summary_ThreeNamed_RestAsMore_OrderByCountThenArrival()
    {
        var q = new PomodoroQuiet(); q.Update(true);
        foreach (var (id, n) in new[] { ("a", "Аа"), ("b", "Бб"), ("c", "Вв"), ("d", "Гг"), ("e", "Дд") }) q.TryRecord(id, n);
        q.TryRecord("e", "Дд"); q.TryRecord("e", "Дд"); q.TryRecord("c", "Вв");
        var s = q.Update(false)!.Value;
        Assert.Equal("Дд ×3, Вв ×2, Аа ×1, и ещё 2", s.Body);
        Assert.Equal("Пока шёл фокус: 8 уведомлений", s.Title);
    }

    [Fact]
    public void Summary_FourApps_OneMore()
    {
        var q = new PomodoroQuiet(); q.Update(true);
        foreach (var (id, n) in new[] { ("a", "Аа"), ("b", "Бб"), ("c", "Вв"), ("d", "Гг") }) q.TryRecord(id, n);
        Assert.Equal("Аа ×1, Бб ×1, Вв ×1, и ещё 1", q.Update(false)!.Value.Body);
    }

    [Fact]
    public void AppsCapped_ButTotalKeepsCounting()
    {
        var q = new PomodoroQuiet(); q.Update(true);
        for (int i = 0; i < PomodoroQuiet.MaxApps + 5; i++) q.TryRecord("app" + i, "App" + i);
        Assert.Equal(PomodoroQuiet.MaxApps + 5, q.Count);
        var s = q.Update(false)!.Value;
        Assert.Contains($"{PomodoroQuiet.MaxApps + 5} ", s.Title);
        Assert.Contains($"и ещё {PomodoroQuiet.MaxApps - PomodoroQuiet.ShownApps}", s.Body);
    }

    [Fact]
    public void AppId_CaseInsensitive_NoName_FallsBackToId()
    {
        var q = new PomodoroQuiet(); q.Update(true);
        q.TryRecord("Tg.App", null); q.TryRecord("tg.app", "Telegram");
        var s = q.Update(false)!.Value;
        Assert.Equal("Tg.App ×2", s.Body);
    }

    [Fact]
    public void NoAppId_StillSuppressed_CountedByName_OrAsOtherApp()
    {
        var q = new PomodoroQuiet(); q.Update(true);
        Assert.True(q.TryRecord("", "Звонилка")); Assert.True(q.TryRecord(null, "Звонилка")); Assert.True(q.TryRecord("", "Будильник"));
        Assert.True(q.TryRecord("", null)); Assert.True(q.TryRecord("  ", ""));
        Assert.Equal(5, q.Count);
        var s = q.Update(false)!.Value;
        Assert.Equal("Звонилка ×2, " + PomodoroQuiet.OtherApp + " ×2, Будильник ×1", s.Body);
    }

    [Fact]
    public void NoAppId_NotActive_ShowAsUsual() => Assert.False(new PomodoroQuiet().TryRecord("", "Звонилка"));

    [Theory]
    [InlineData(1, "уведомление")]
    [InlineData(2, "уведомления")]
    [InlineData(4, "уведомления")]
    [InlineData(5, "уведомлений")]
    [InlineData(11, "уведомлений")]
    [InlineData(12, "уведомлений")]
    [InlineData(14, "уведомлений")]
    [InlineData(21, "уведомление")]
    [InlineData(22, "уведомления")]
    [InlineData(100, "уведомлений")]
    [InlineData(111, "уведомлений")]
    public void Plural(int n, string word) => Assert.Equal(word, PomodoroQuiet.Plural(n));

    [Fact]
    public void Concurrent_Records_NoLostCounts()
    {
        var q = new PomodoroQuiet(); q.Update(true);
        System.Threading.Tasks.Parallel.For(0, 1000, i => q.TryRecord("a" + (i % 7), "A"));
        Assert.Equal(1000, q.Count);
    }

    // ---------- сборка ----------

    [Fact]
    public void Wiring_OnPomodoroChanged_AndSettings_NoTimer_NoContentInLog()
    {
        var app = File.ReadAllText(RepoFile("App.xaml.cs"));
        Assert.Contains("_notifications.IsQuiet = (id, name) => Quiet.TryRecord(id, name);", app);
        Assert.Contains("Pomodoro.Changed += () => Dispatcher.BeginInvoke(new Action(RefreshQuiet));", app);
        Assert.Contains("PomodoroQuiet.IsActive(Settings.PomodoroQuiet, Pomodoro.State, Pomodoro.Phase)", app);
        Assert.Contains("RefreshQuiet(); // флажок", app);
        Assert.Contains("if (summary is { } s)", app);
        var svc = File.ReadAllText(RepoFile("Services/NotificationService.cs"));
        int muted = svc.IndexOf("if (muted)", StringComparison.Ordinal);
        int quiet = svc.IndexOf("if (quiet)", StringComparison.Ordinal);
        int parse = svc.IndexOf("var entry = await ToEntryAsync(n);", StringComparison.Ordinal);
        Assert.True(muted > 0 && muted < quiet && quiet < parse); // отключённое — раньше и в счёт не идёт; тихое не разбираем
        Assert.Contains("quiet app {(seenId.Length > 0 ? seenId : \"(no id)\")}", svc);
        Assert.Contains("try { quiet = IsQuiet?.Invoke(seenId, seenName) == true; } catch { }", svc);
        Assert.DoesNotContain("Timer", File.ReadAllText(RepoFile("Core/PomodoroQuiet.cs")));
    }
}
