using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>уведомления: приложения можно отключить, повторы одного отправителя склеиваются в одно с «×N».</summary>
public class Tv99Tests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    private static readonly DateTime T0 = new(2026, 12, 19, 20, 0, 0, DateTimeKind.Utc);

    private sealed class Clock { public DateTime Now = T0; }

    private static (IslandQueue q, Clock c) MakeQueue(int mergeSeconds = 10)
    {
        var c = new Clock();
        var q = new IslandQueue(20, TimeSpan.FromSeconds(5), () => c.Now) { MergeWindow = () => NotificationPolicy.MergeWindow(mergeSeconds) };
        return (q, c);
    }

    private static IslandItem N(string app, string who, string body, IslandPriority p = IslandPriority.Normal) =>
        new() { AppName = app, Title = who, Body = body, Priority = p, MergeKey = app + "\n" + who };

    // ---------- фильтр ----------

    [Fact]
    public void Muted_ListedApp_IsMuted_CaseInsensitive() =>
        Assert.True(NotificationPolicy.IsMuted("TelegramDesktop.Telegram", new[] { "other", "telegramdesktop.telegram" }));

    [Fact]
    public void Muted_NotListed_NullEmpty_NoId_NotMuted()
    {
        Assert.False(NotificationPolicy.IsMuted("a", new[] { "b" }));
        Assert.False(NotificationPolicy.IsMuted("a", null));
        Assert.False(NotificationPolicy.IsMuted("a", Array.Empty<string>()));
        Assert.False(NotificationPolicy.IsMuted("", new[] { "" }));
        Assert.False(NotificationPolicy.IsMuted(null, new[] { "a" }));
    }

    [Fact]
    public void Known_AddsNew_UpdatesName_NoChangeIsFalse()
    {
        var l = new List<KnownNotificationApp>();
        Assert.True(NotificationPolicy.Remember(l, "a.b", "App"));
        Assert.False(NotificationPolicy.Remember(l, "A.B", "App"));      // тот же id (регистр) и имя — без записи в настройки
        Assert.True(NotificationPolicy.Remember(l, "a.b", "App 2"));
        Assert.Equal("App 2", Assert.Single(l).Name);
        Assert.True(NotificationPolicy.Remember(l, "x", ""));
        Assert.Equal("x", l[1].Name);                                      // нет имени — показываем id
        Assert.False(NotificationPolicy.Remember(l, "", "n"));
        Assert.False(NotificationPolicy.Remember(l, null, "n"));
    }

    [Fact]
    public void Known_Overflow_DropsOldest_At50()
    {
        var l = new List<KnownNotificationApp>();
        for (int i = 0; i < 52; i++) NotificationPolicy.Remember(l, "id" + i, "n" + i);
        Assert.Equal(50, l.Count);
        Assert.Equal("id2", l[0].Id); Assert.Equal("id51", l[^1].Id);
    }

    // ---------- склейка ----------

    [Fact]
    public void Merge_SeriesFromOneSender_BecomesOneWithRepeat()
    {
        var (q, c) = MakeQueue();
        q.Enqueue(N("TG", "Иван", "раз"));
        c.Now = T0.AddSeconds(2); q.Enqueue(N("TG", "Иван", "два"));
        c.Now = T0.AddSeconds(4); q.Enqueue(N("TG", "Иван", "три"));
        Assert.Equal(1, q.Count);
        Assert.True(q.TryDequeue(out var it));
        Assert.Equal(3, it!.Repeat); Assert.Equal("три", it.Body); // свежий текст
    }

    [Fact]
    public void Merge_DifferentSenders_NotMerged()
    {
        var (q, c) = MakeQueue();
        q.Enqueue(N("TG", "Иван", "а")); q.Enqueue(N("TG", "Пётр", "б")); q.Enqueue(N("Mail", "Иван", "в"));
        Assert.Equal(3, q.Count);
    }

    [Fact]
    public void Merge_WindowCountedFromFirstInSeries_ThenNewOne()
    {
        var (q, c) = MakeQueue(10);
        q.Enqueue(N("TG", "Иван", "1"));
        c.Now = T0.AddSeconds(9); q.Enqueue(N("TG", "Иван", "2"));   // внутри окна
        c.Now = T0.AddSeconds(10); q.Enqueue(N("TG", "Иван", "3"));  // окно от первого вышло — новое событие
        Assert.Equal(2, q.Count);
    }

    [Fact]
    public void Merge_Zero_Off()
    {
        var (q, c) = MakeQueue(0);
        q.Enqueue(N("TG", "Иван", "1")); c.Now = T0.AddSeconds(1); q.Enqueue(N("TG", "Иван", "2"));
        Assert.Equal(2, q.Count);
    }

    [Fact]
    public void Merge_NoWindowDelegate_Off()
    {
        var c = new Clock(); var q = new IslandQueue(20, TimeSpan.FromSeconds(5), () => c.Now);
        q.Enqueue(N("TG", "Иван", "1")); c.Now = T0.AddSeconds(1); q.Enqueue(N("TG", "Иван", "2"));
        Assert.Equal(2, q.Count);
    }

    [Fact]
    public void Merge_High_NotMerged_NeitherAsNewNorAsOld()
    {
        var (q, c) = MakeQueue();
        q.Enqueue(N("TG", "Иван", "1", IslandPriority.High)); c.Now = T0.AddSeconds(1);
        q.Enqueue(N("TG", "Иван", "2", IslandPriority.High));
        q.Enqueue(N("TG", "Иван", "3"));
        Assert.Equal(3, q.Count);
    }

    [Fact]
    public void Merge_HighIncoming_NotMergedIntoNormalOld()
    {
        var (q, c) = MakeQueue();
        q.Enqueue(N("TG", "Иван", "1")); c.Now = T0.AddSeconds(1);
        q.Enqueue(N("TG", "Иван", "2", IslandPriority.High));
        Assert.Equal(2, q.Count);
    }

    [Fact]
    public void Merge_ThenIdenticalAfterWindow_StillDroppedAsDuplicate()
    {
        var (q, c) = MakeQueue(10);
        q.Enqueue(N("TG", "Иван", "1")); c.Now = T0.AddSeconds(1); q.Enqueue(N("TG", "Иван", "2"));
        c.Now = T0.AddSeconds(30);
        Assert.False(q.Enqueue(N("TG", "Иван", "2"))); // последнее содержимое запомнено после склейки
        Assert.Equal(1, q.Count);
    }

    [Fact]
    public void Merge_AlreadyShown_NotTouched_NewOneQueued()
    {
        var (q, c) = MakeQueue();
        q.Enqueue(N("TG", "Иван", "1"));
        Assert.True(q.TryDequeue(out var shown));                    // показано
        c.Now = T0.AddSeconds(1); q.Enqueue(N("TG", "Иван", "2"));
        Assert.Equal(1, shown!.Repeat);
        Assert.True(q.TryDequeue(out var next)); Assert.Equal(1, next!.Repeat); Assert.Equal("2", next.Body);
    }

    [Fact]
    public void Merge_NoKey_NeverMerged()
    {
        var (q, c) = MakeQueue();
        q.Enqueue(new IslandItem { AppName = "P", Title = "t", Body = "1" });
        q.Enqueue(new IslandItem { AppName = "P", Title = "t", Body = "2" });
        Assert.Equal(2, q.Count);
    }

    [Fact]
    public void Merge_ReplacesInPlace_OrderKept_AndKeepsOnClickOfLatest()
    {
        var (q, c) = MakeQueue();
        q.Enqueue(N("A", "x", "1")); q.Enqueue(N("B", "y", "1"));
        int clicked = 0;
        c.Now = T0.AddSeconds(1);
        q.Enqueue(new IslandItem { AppName = "A", Title = "x", Body = "2", MergeKey = "A\nx", OnClick = () => clicked++ });
        Assert.Equal(2, q.Count);
        Assert.True(q.TryDequeue(out var first)); Assert.Equal("A", first!.AppName); Assert.Equal(2, first.Repeat);
        first.OnClick!(); Assert.Equal(1, clicked);
        Assert.True(q.TryDequeue(out var second)); Assert.Equal("B", second!.AppName);
    }

    [Fact]
    public void Merge_StillSuppressedByDoNotDisturb_AndDuplicatesStillDropped()
    {
        var (q, c) = MakeQueue();
        q.Suppress = () => true;
        Assert.False(q.Enqueue(N("TG", "Иван", "1"))); Assert.Equal(0, q.Count);
        q.Suppress = null;
        Assert.True(q.Enqueue(N("TG", "Иван", "1")));
        // тот же текст, но первый уже показан — дубль в окне дубля отбрасывается как раньше
        Assert.True(q.TryDequeue(out _));
        c.Now = T0.AddSeconds(1);
        Assert.False(q.Enqueue(N("TG", "Иван", "1")));
    }

    // ---------- одинаковый текст ----------

    private static IslandItem W(uint id, string body = "привет") =>
        new() { AppName = "TG", Title = "Иван", Body = body, MergeKey = "TG\nИван", SourceId = id };

    [Fact]
    public void Identical_AfterFirstShown_CountedAsRepeats()
    {
        var (q, c) = MakeQueue();
        q.Enqueue(W(1));
        Assert.True(q.TryDequeue(out var shown));
        c.Now = T0.AddSeconds(1.5); Assert.True(q.Enqueue(W(2)));
        c.Now = T0.AddSeconds(3); Assert.True(q.Enqueue(W(3)));
        Assert.Equal(1, shown!.Repeat);
        Assert.True(q.TryDequeue(out var next)); Assert.Equal(3, next!.Repeat); Assert.Equal(3u, next.SourceId);
        Assert.Equal(0, q.Count);
    }

    [Fact]
    public void Identical_AllStillQueued_Counted()
    {
        var (q, c) = MakeQueue();
        q.Enqueue(W(1)); q.Enqueue(W(2)); q.Enqueue(W(3));
        Assert.True(q.TryDequeue(out var item)); Assert.Equal(3, item!.Repeat);
    }

    [Fact]
    public void SameNotificationTwice_NotCounted()
    {
        var (q, c) = MakeQueue();
        Assert.True(q.Enqueue(W(1)));
        Assert.False(q.Enqueue(W(1)));                       // пока в очереди
        Assert.True(q.TryDequeue(out var shown)); Assert.Equal(1, shown!.Repeat);
        c.Now = T0.AddSeconds(1); Assert.False(q.Enqueue(W(1))); // уже показано
        c.Now = T0.AddSeconds(2); Assert.True(q.Enqueue(W(2)));
        c.Now = T0.AddSeconds(3); Assert.False(q.Enqueue(W(1))); // после другого
        Assert.False(q.Enqueue(W(2)));                       // склеенное или поставленное — тоже помнится
        c.Now = T0.AddSeconds(60); Assert.False(q.Enqueue(W(1)));
        Assert.True(q.TryDequeue(out var next)); Assert.Equal(2, next!.Repeat);
    }

    [Fact]
    public void SameNotificationTwice_AfterBeingMerged_NotCounted()
    {
        var (q, c) = MakeQueue();
        q.Enqueue(W(1)); q.Enqueue(W(2)); Assert.False(q.Enqueue(W(2)));
        Assert.True(q.TryDequeue(out var item)); Assert.Equal(2, item!.Repeat);
    }

    [Fact]
    public void Identical_WindowCountedFromFirst_ThenNewSeriesNotLost()
    {
        var (q, c) = MakeQueue(10);
        q.Enqueue(W(1)); q.TryDequeue(out _);
        c.Now = T0.AddSeconds(9); q.Enqueue(W(2)); Assert.True(q.TryDequeue(out var second)); Assert.Equal(2, second!.Repeat);
        c.Now = T0.AddSeconds(11); Assert.True(q.Enqueue(W(3))); // 2 с после предыдущего, но серия кончилась
        Assert.True(q.TryDequeue(out var third)); Assert.Equal(1, third!.Repeat);
    }

    [Fact]
    public void Identical_MergeOff_DroppedAsBefore()
    {
        var (q, c) = MakeQueue(0);
        q.Enqueue(W(1)); q.TryDequeue(out _);
        c.Now = T0.AddSeconds(1); Assert.False(q.Enqueue(W(2)));
    }

    // ---------- настройки ----------

    [Fact]
    public void Settings_Defaults_AndOldFile()
    {
        var s = new AppSettings();
        Assert.Equal(10, s.NotificationMergeSeconds); Assert.Null(s.MutedNotificationApps); Assert.Null(s.KnownNotificationApps);
        var old = AppSettings.FromJson("{\"NotificationSeconds\":7}");
        Assert.Equal(10, old.NotificationMergeSeconds); Assert.Null(old.MutedNotificationApps);
        var withList = AppSettings.FromJson("{\"MutedNotificationApps\":[\"a\"],\"KnownNotificationApps\":[{\"Id\":\"a\",\"Name\":\"A\"}],\"NotificationMergeSeconds\":0}");
        Assert.Equal(new[] { "a" }, withList.MutedNotificationApps); Assert.Equal("A", withList.KnownNotificationApps![0].Name); Assert.Equal(0, withList.NotificationMergeSeconds);
    }

    [Fact]
    public void MergeWindow_Clamped()
    {
        Assert.Equal(TimeSpan.Zero, NotificationPolicy.MergeWindow(-5));
        Assert.Equal(TimeSpan.Zero, NotificationPolicy.MergeWindow(0));
        Assert.Equal(TimeSpan.FromSeconds(10), NotificationPolicy.MergeWindow(10));
        Assert.Equal(TimeSpan.FromSeconds(120), NotificationPolicy.MergeWindow(100000));
    }

    // ---------- сборка ----------

    [Fact]
    public void Wiring_MutedChecked_BeforeParsing_NoContentInLog_NoTimers()
    {
        var svc = File.ReadAllText(RepoFile("Services/NotificationService.cs"));
        Assert.Contains("if (muted)", svc);
        int muted = svc.IndexOf("IsAppMuted?.Invoke(seenId)", StringComparison.Ordinal);
        int parse = svc.IndexOf("var entry = await ToEntryAsync(n);", StringComparison.Ordinal);
        Assert.True(muted > 0 && muted < parse); // заглушённое не разбираем и иконку не грузим
        Assert.Contains("Log.Write($\"notif {n.Id}: muted app {seenId}\");", svc);
        Assert.Contains("MergeKey = entry.AppId + \"\\n\" + entry.Title,", svc);
        Assert.Contains("SourceId = n.Id,", svc);
        var app = File.ReadAllText(RepoFile("App.xaml.cs"));
        Assert.Contains("NotificationPolicy.IsMuted(id, Settings.MutedNotificationApps)", app);
        Assert.Contains("Queue.MergeWindow = () => NotificationPolicy.MergeWindow(Settings.NotificationMergeSeconds);", app);
        Assert.Contains("if (NotificationPolicy.Remember(Settings.KnownNotificationApps, id, name)) Settings.Save();", app);
        var q = File.ReadAllText(RepoFile("Core/IslandQueue.cs"));
        Assert.DoesNotContain("Timer", q);
    }
}

/// <summary>строка журнала о показанном уведомлении не пропускает чужие управляющие символы.</summary>
public class Tv104LogLineTests
{
    [Fact]
    public void SeenLine_CleansAndCutsNameAndId()
    {
        var line = NotificationPolicy.SeenLine(7, "Бан\r\nnotif 8: \u202Eфейк", "id\n\u200B" + new string('a', 400));
        Assert.Equal("notif 7: 'Банnotif 8: фейк' (id" + new string('a', SafeText.MaxAppId - 2) + ")", line);
        Assert.Equal("notif 1: '" + new string('n', SafeText.MaxAppName) + "' ()", NotificationPolicy.SeenLine(1, new string('n', 500), null));
    }

    [Fact]
    public void Service_LogsShownNotification_OnlyThroughSeenLine()
    {
        var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "DynamicIsland.csproj"))) dir = dir.Parent;
        var svc = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "Services", "NotificationService.cs"));
        Assert.Contains("Log.Write(NotificationPolicy.SeenLine(n.Id, entry.AppName, entry.AppId));", svc);
        Assert.DoesNotContain("{entry.App", svc);
    }
}

/// <summary>чужие строки (id и имя уведомляющего приложения) чистятся и обрезаются до записи в настройки, журнал и сводки.</summary>
public class Tv99SafeTextTests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Fact]
    public void Clean_RemovesControlNewlinesFormat_Trims()
    {
        Assert.Equal("AB", SafeText.Clean("A\r\n\tB\0", 50));
        Assert.Equal("ab", SafeText.Clean("a\u202Eb\u200B", 50));       // направление текста, нулевая ширина
        Assert.Equal("abc", SafeText.Clean("a\u2028b\u2029c", 50));       // разделители строк/абзацев
        Assert.Equal("a b", SafeText.Clean("  a b  ", 50));
        Assert.Equal("", SafeText.Clean(null, 5)); Assert.Equal("", SafeText.Clean("", 5)); Assert.Equal("", SafeText.Clean("abc", 0));
    }

    [Fact]
    public void Clean_Truncates_KeepsSurrogatePairs_DropsLoneOnes()
    {
        Assert.Equal(new string('x', 10), SafeText.Clean(new string('x', 500), 10));
        Assert.Equal("😀😀", SafeText.Clean("😀😀😀", 4));               // 4 символа = две пары
        Assert.Equal("😀", SafeText.Clean("😀😀", 3));                   // третью пару не рвём
        Assert.Equal("ab", SafeText.Clean("a\uD83Db\uDE00", 10));        // одиночные суррогаты убираются
    }

    [Fact]
    public void Remember_CleansAndLimits_IdAndName()
    {
        var l = new List<KnownNotificationApp>();
        Assert.True(NotificationPolicy.Remember(l, "app\r\nid" + new string('z', 400), "Имя\n" + new string('n', 400)));
        var a = Assert.Single(l);
        Assert.Equal(SafeText.MaxAppId, a.Id.Length); Assert.Equal(SafeText.MaxAppName, a.Name.Length);
        Assert.DoesNotContain('\n', a.Id); Assert.DoesNotContain('\r', a.Id); Assert.DoesNotContain('\n', a.Name);
        Assert.False(NotificationPolicy.Remember(l, "\r\n\u200B", "n")); // после чистки id пустой — не запоминаем
    }

    [Fact]
    public void Remember_SameLongIdTwice_NotDuplicated_NoResave()
    {
        var l = new List<KnownNotificationApp>(); var id = "i" + new string('q', 600);
        Assert.True(NotificationPolicy.Remember(l, id, "N")); Assert.False(NotificationPolicy.Remember(l, id, "N"));
        Assert.Single(l);
    }

    [Fact]
    public void IsMuted_UsesSameCleanedForm_AsSavedList()
    {
        var l = new List<KnownNotificationApp>(); var raw = "a\nb" + new string('k', 400);
        NotificationPolicy.Remember(l, raw, "N");
        Assert.True(NotificationPolicy.IsMuted(raw, new[] { l[0].Id }));
    }

    [Fact]
    public void Wiring_ServiceCleansBeforeLogAndSave()
    {
        var svc = File.ReadAllText(RepoFile("Services/NotificationService.cs"));
        int clean = svc.IndexOf("seenId = SafeText.Clean(seenId, SafeText.MaxAppId);", StringComparison.Ordinal);
        int cleanName = svc.IndexOf("seenName = SafeText.Clean(seenName, SafeText.MaxAppName);", StringComparison.Ordinal);
        int seen = svc.IndexOf("AppSeen?.Invoke(seenId, seenName)", StringComparison.Ordinal);
        int log = svc.IndexOf("muted app {seenId}", StringComparison.Ordinal);
        Assert.True(clean > 0 && cleanName > 0 && clean < seen && cleanName < seen && seen < log);
    }
}

/// <summary>руками испорченные списки приложений в settings.json не роняют окно настроек.</summary>
public class Tv99SettingsFileTests
{
    [Fact]
    public void NullAndBlankElements_Dropped_FromBothLists()
    {
        var s = AppSettings.FromJson("{\"MutedNotificationApps\":[null,\"a\",\"\",\"  \"],\"KnownNotificationApps\":[null,{\"Id\":\"x\",\"Name\":\"X\"},{\"Id\":null,\"Name\":\"n\"},{\"Id\":\"\",\"Name\":\"n\"},null]}");
        Assert.Equal(new[] { "a" }, s.MutedNotificationApps);
        var k = Assert.Single(s.KnownNotificationApps!);
        Assert.Equal("x", k.Id); Assert.Equal("X", k.Name);
    }

    [Fact]
    public void NullName_BecomesId_NoNre_AndRememberWorksAfterLoad()
    {
        var s = AppSettings.FromJson("{\"KnownNotificationApps\":[{\"Id\":\"x\",\"Name\":null}]}");
        Assert.Equal("x", s.KnownNotificationApps![0].Name);
        Assert.True(NotificationPolicy.Remember(s.KnownNotificationApps, "y", "Y")); // Find по списку не падает
        Assert.Equal(2, s.KnownNotificationApps.Count);
    }

    [Fact]
    public void LongAndControlStrings_FromFile_Cleaned_AndKnownCapped()
    {
        var items = string.Join(",", Enumerable.Range(0, 60).Select(i => "{\"Id\":\"id" + i + "\",\"Name\":\"n" + i + "\"}"));
        var s = AppSettings.FromJson("{\"KnownNotificationApps\":[" + items + "],\"MutedNotificationApps\":[\"a\\r\\nb" + new string('k', 400) + "\"]}");
        Assert.Equal(NotificationPolicy.MaxKnownApps, s.KnownNotificationApps!.Count);
        Assert.Equal("id10", s.KnownNotificationApps[0].Id);
        var m = Assert.Single(s.MutedNotificationApps!);
        Assert.Equal(SafeText.MaxAppId, m.Length); Assert.DoesNotContain('\n', m);
    }

    [Fact]
    public void NullLists_StayNull_AndCleanIsCalledOnLoad()
    {
        var s = AppSettings.FromJson("{}");
        Assert.Null(s.MutedNotificationApps); Assert.Null(s.KnownNotificationApps);
        var src = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path_()) !, "..", "..", "Core", "AppSettings.cs")));
        Assert.Contains("s.CleanNotificationLists();", src);
    }

    private static string Path_([CallerFilePath] string here = "") => here;
}
