using System;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv169ChatCooldownTests
{
    private static IslandItem Msg(string chat, string body, uint id, IslandPriority p = IslandPriority.Normal) =>
        new() { AppName = "Telegram", Title = chat, Body = body, SourceId = id, MergeKey = "tg\n" + chat, Priority = p };

    private static (IslandQueue q, Func<DateTime> now, Action<int> adv) Make(int cooldownSec)
    {
        var t = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var q = new IslandQueue(20, TimeSpan.FromSeconds(5), () => t)
        {
            MergeWindow = () => TimeSpan.FromSeconds(10),
            ChatCooldown = () => TimeSpan.FromSeconds(cooldownSec),
        };
        return (q, () => t, s => t = t.AddSeconds(s));
    }

    [Fact]
    public void SecondMessageOfSameChat_WaitsForCooldown_ThenShownOnceWithCount()
    {
        var (q, _, adv) = Make(45);
        q.Enqueue(Msg("Мама", "1", 1));
        Assert.True(q.TryDequeue(out var first));
        adv(20);
        q.Enqueue(Msg("Мама", "2", 2));
        adv(20);
        q.Enqueue(Msg("Мама", "3", 3));           // позже окна склейки 10 с, но чат «тихий» — склеивается в ждущее
        Assert.Equal(1, q.Count);
        Assert.False(q.TryDequeue(out _));        // 40 с < 45 с — ждёт
        Assert.NotNull(q.HoldRemaining());
        adv(10);
        Assert.True(q.TryDequeue(out var batch));
        Assert.Equal("3", batch!.Body);
        Assert.Equal(2, batch.Repeat);
        Assert.Null(q.HoldRemaining());
    }

    [Fact]
    public void OtherChat_AndHighPriority_AreNotHeld()
    {
        var (q, _, adv) = Make(45);
        q.Enqueue(Msg("Мама", "1", 1)); q.TryDequeue(out _);
        adv(5);
        q.Enqueue(Msg("Работа", "x", 2));
        Assert.True(q.TryDequeue(out var other));
        Assert.Equal("Работа", other!.Title);
        q.Enqueue(Msg("Мама", "срочно", 3, IslandPriority.High));
        Assert.True(q.TryDequeue(out var high));
        Assert.Equal("срочно", high!.Body);
    }

    [Fact]
    public void CooldownZero_BehavesAsBefore()
    {
        var (q, _, adv) = Make(0);
        q.Enqueue(Msg("Мама", "1", 1)); q.TryDequeue(out _);
        adv(15);
        q.Enqueue(Msg("Мама", "2", 2));
        Assert.True(q.TryDequeue(out var second));
        Assert.Equal("2", second!.Body);
        Assert.Null(q.HoldRemaining());
    }

    [Fact]
    public void Policy_ClampsCooldown()
    {
        Assert.Equal(TimeSpan.Zero, NotificationPolicy.ChatCooldown(-5));
        Assert.Equal(TimeSpan.FromSeconds(300), NotificationPolicy.ChatCooldown(9999));
        Assert.Equal(45, new AppSettings().ChatCooldownSeconds);
    }
}

public class Tv169TrackToastTests
{
    [Theory]
    [InlineData(true, false, false, false, true)]    // обычный режим — как всегда
    [InlineData(true, true, false, false, false)]    // раскрыта — не показываем
    [InlineData(true, false, true, false, false)]    // полноэкранное, выключено — тишина
    [InlineData(true, false, true, true, true)]      // полноэкранное, включено
    [InlineData(false, false, false, true, false)]   // не новый трек
    public void ShouldShow_Table(bool nt, bool exp, bool fs, bool en, bool expected)
        => Assert.Equal(expected, TrackToastPolicy.ShouldShow(nt, exp, fs, en));

    [Fact]
    public void Default_Off() => Assert.False(new AppSettings().TrackToastInFullscreen);
}
