using System;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class IslandQueueTests
{
    private static IslandItem Item(string title, string? app = "App", string? body = null) =>
        new() { AppName = app, Title = title, Body = body };

    [Fact]
    public void Capacity_DropsOldest()
    {
        var q = new IslandQueue(capacity: 3, TimeSpan.Zero, null);
        for (int i = 0; i < 5; i++) q.Enqueue(Item($"t{i}"));

        Assert.Equal(3, q.Count);
        Assert.True(q.TryDequeue(out var first));
        Assert.Equal("t2", first.Title);
    }

    [Fact]
    public void DefaultCapacity_Is20()
    {
        var q = new IslandQueue();
        for (int i = 0; i < 100; i++) q.Enqueue(Item($"t{i}"));
        Assert.Equal(IslandQueue.DefaultCapacity, q.Count);
        Assert.Equal(20, IslandQueue.DefaultCapacity);
    }

    [Fact]
    public void ExactDuplicateInARow_IsDropped()
    {
        var q = new IslandQueue();
        int added = 0;
        q.ItemAdded += () => added++;

        Assert.True(q.Enqueue(Item("same", body: "b")));
        Assert.False(q.Enqueue(Item("same", body: "b")));
        Assert.False(q.Enqueue(Item("same", body: "b")));

        Assert.Equal(1, q.Count);
        Assert.Equal(1, added);
    }

    [Theory]
    [InlineData("Other", "same", "b")]
    [InlineData("App", "other", "b")]
    [InlineData("App", "same", "other")]
    [InlineData("App", "same", null)]
    public void DifferentContent_IsKept(string app, string title, string? body)
    {
        var q = new IslandQueue();
        q.Enqueue(Item("same", "App", "b"));
        Assert.True(q.Enqueue(Item(title, app, body)));
        Assert.Equal(2, q.Count);
    }

    [Fact]
    public void Duplicate_NotInARow_IsKept()
    {
        var q = new IslandQueue();
        q.Enqueue(Item("a"));
        q.Enqueue(Item("b"));
        Assert.True(q.Enqueue(Item("a")));
        Assert.Equal(3, q.Count);
    }

    [Fact]
    public void Duplicate_RightAfterDequeue_IsDropped_UntilWindowPasses()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var q = new IslandQueue(20, TimeSpan.FromSeconds(5), () => now);

        q.Enqueue(Item("flood"));
        Assert.True(q.TryDequeue(out _)); // показан
        now = now.AddSeconds(1);
        Assert.False(q.Enqueue(Item("flood")));

        now = now.AddSeconds(10);
        Assert.True(q.Enqueue(Item("flood")));
    }
}
