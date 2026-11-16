using System;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv26Tests
{
    private static IslandItem Item(string t, IslandPriority p = IslandPriority.Normal) =>
        new() { AppName = "A", Title = t, Priority = p };

    [Fact]
    public void Suppress_DropsNormalAndLow_KeepsHigh()
    {
        var q = new IslandQueue { Suppress = () => true };
        Assert.False(q.Enqueue(Item("n")));
        Assert.False(q.Enqueue(Item("l", IslandPriority.Low)));
        Assert.True(q.Enqueue(Item("h", IslandPriority.High)));
        Assert.Equal(1, q.Count);
    }

    [Fact]
    public void SuppressOff_AcceptsAll()
    {
        var q = new IslandQueue { Suppress = () => false };
        Assert.True(q.Enqueue(Item("n")));
    }

    [Fact]
    public void SuppressedItem_DoesNotRaiseItemAdded()
    {
        var q = new IslandQueue { Suppress = () => true };
        int added = 0;
        q.ItemAdded += () => added++;
        q.Enqueue(Item("n"));
        Assert.Equal(0, added);
    }

    [Fact]
    public void Dequeue_HigherPriorityFirst_FifoWithinSame()
    {
        var q = new IslandQueue();
        q.Enqueue(Item("l1", IslandPriority.Low));
        q.Enqueue(Item("n1"));
        q.Enqueue(Item("h1", IslandPriority.High));
        q.Enqueue(Item("n2"));
        string[] order = new string[4];
        for (int i = 0; i < 4; i++) { Assert.True(q.TryDequeue(out var it)); order[i] = it.Title; }
        Assert.Equal(new[] { "h1", "n1", "n2", "l1" }, order);
    }

    [Fact]
    public void Overflow_DropsOldestOfLowestPriority()
    {
        var q = new IslandQueue(3, TimeSpan.Zero, null);
        q.Enqueue(Item("h", IslandPriority.High));
        q.Enqueue(Item("l", IslandPriority.Low));
        q.Enqueue(Item("n"));
        q.Enqueue(Item("n2")); // переполнение: уходит Low, а не самый старый High
        var titles = new System.Collections.Generic.List<string>();
        while (q.TryDequeue(out var it)) titles.Add(it.Title);
        Assert.Equal(new[] { "h", "n", "n2" }, titles);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(1, false)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    public void BusyStates(int state, bool busy) => Assert.Equal(busy, FullscreenState.IsBusyState(state));

    [Fact]
    public void QuietSetting_DefaultsOn_AndSurvivesOldFile()
    {
        Assert.True(new AppSettings().QuietDuringFullscreen);
        Assert.True(AppSettings.FromJson("{\"Opacity\":0.5}").QuietDuringFullscreen);
        Assert.False(AppSettings.FromJson("{\"QuietDuringFullscreen\":false}").QuietDuringFullscreen);
    }
}
