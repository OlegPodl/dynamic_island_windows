using System;
using System.Linq;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class NotificationHistoryTests
{
    [Fact]
    public void CanOpen_NeedsBothIdAndAppId()
    {
        var h = new NotificationHistory();
        h.Add("A", "t1", "b", 5, "tg.app");
        h.Add("A", "t2", "b", 6, null);
        h.Add("A", "t3", "b", null, "tg.app");
        h.Add("A", "t4", "b");
        var s = h.Snapshot();
        Assert.False(s[0].CanOpen); // t4
        Assert.False(s[1].CanOpen); // t3: без Id
        Assert.False(s[2].CanOpen); // t2: без AppId
        Assert.True(s[3].CanOpen);  // t1
        Assert.Equal("tg.app", s[3].AppId);
    }

    [Fact]
    public void AppId_IsCleaned()
    {
        var h = new NotificationHistory();
        h.Add("A", "t", "b", 1, "x\u0007y" + new string('z', 600));
        var id = h.Snapshot().Single().AppId!;
        Assert.DoesNotContain('\u0007', id);
        Assert.True(id.Length <= SafeText.MaxAppId);
    }

    [Fact]
    public void NewestFirst_AndCapped()
    {
        var h = new NotificationHistory();
        for (int i = 0; i < NotificationHistory.Capacity + 5; i++) h.Add("App", "t" + i, "b");
        var s = h.Snapshot();
        Assert.Equal(NotificationHistory.Capacity, s.Count);
        Assert.Equal("t" + (NotificationHistory.Capacity + 4), s[0].Title);
        Assert.Equal("t5", s[^1].Title);
    }

    [Fact]
    public void OtpCodeIsMasked_InTitleAndBody_NoDigitsLeft()
    {
        var h = new NotificationHistory();
        h.Add("Банк", "Код 123456", "Ваш код подтверждения: 482 913. Никому не сообщайте.");
        var r = h.Snapshot().Single();
        Assert.DoesNotContain(r.Title, char.IsDigit);
        Assert.DoesNotContain(r.Body, char.IsDigit);
        Assert.Contains("\u2022\u2022\u2022", r.Body);
        Assert.Contains("Никому не сообщайте", r.Body);
    }

    [Fact]
    public void OrdinaryNotification_KeepsDigits()
    {
        var h = new NotificationHistory();
        h.Add("Почта", "Счёт 2024", "Заказ 15 отправлен в 12:30");
        var r = h.Snapshot().Single();
        Assert.Equal("Счёт 2024", r.Title);
        Assert.Contains("15", r.Body);
    }

    [Fact]
    public void LongTexts_AreTrimmed_AndControlsRemoved()
    {
        var h = new NotificationHistory();
        h.Add("A\u0007pp", new string('x', 500), new string('y', 900) + "\u202e");
        var r = h.Snapshot().Single();
        Assert.True(r.Title.Length <= NotificationHistory.MaxTitle);
        Assert.True(r.Body.Length <= NotificationHistory.MaxBody);
        Assert.DoesNotContain(r.AppName, c => char.IsControl(c));
        Assert.DoesNotContain(r.Body, c => c == '\u202e');
    }

    [Fact]
    public void Empty_NotStored()
    {
        var h = new NotificationHistory();
        h.Add("App", "  ", null);
        Assert.Equal(0, h.Count);
    }

    [Fact]
    public void Changed_FiresOnAddAndClear()
    {
        var h = new NotificationHistory(); int n = 0;
        h.Changed += () => n++;
        h.Add("A", "t", "b"); h.Clear();
        Assert.Equal(2, n);
        Assert.Equal(0, h.Count);
    }

    [Fact]
    public void Retain_DropsRecordsGoneFromCenter_KeepsOthers()
    {
        var t = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
        var h = new NotificationHistory(() => t); int n = 0;
        h.Add("TG", "read", "b", 1); h.Add("TG", "unread", "b", 2); h.Add("X", "noid", "b");
        h.Changed += () => n++;
        h.Retain(new System.Collections.Generic.HashSet<uint> { 2 }, t.AddSeconds(1));
        Assert.Equal(new[] { "noid", "unread" }, h.Snapshot().Select(r => r.Title).ToArray());
        Assert.Equal(1, n);
    }

    [Fact]
    public void Retain_KeepsRecordsNewerThanPollStart()
    {
        var t = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
        var h = new NotificationHistory(() => t);
        h.Add("TG", "fresh", "b", 5);
        h.Retain(new System.Collections.Generic.HashSet<uint>(), t); // запись пришла не раньше начала сверки
        Assert.Equal(1, h.Count);
    }

    [Theory]
    [InlineData(0, "сейчас")]
    [InlineData(59, "сейчас")]
    [InlineData(60, "1 мин")]
    [InlineData(3599, "59 мин")]
    [InlineData(3600, "1 ч")]
    [InlineData(86399, "23 ч")]
    [InlineData(86400, "вчера")]
    public void Age_Boundaries(int seconds, string expected)
    {
        var now = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(expected, NotificationHistory.Age(now.AddSeconds(-seconds), now));
    }
}
