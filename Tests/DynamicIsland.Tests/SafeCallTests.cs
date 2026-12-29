using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

[Collection("SafeCall")]
public class SafeCallTests
{
    public SafeCallTests() => SafeCall.ResetForTests();

    [Fact] public void Try_Throws_ReturnsNull() => Assert.Null(SafeCall.Try<string>("c", "a", () => throw new InvalidOperationException()));
    [Fact] public void Try_Ok_ReturnsValue() => Assert.Equal("x", SafeCall.Try("c", "a", () => "x"));
    [Fact] public async Task TryAsync_ThrowsSynchronously_ReturnsNull() =>
        Assert.Null(await SafeCall.TryAsync<string>("c", "a", () => throw new System.Runtime.InteropServices.COMException()));
    [Fact] public async Task TryAsync_FaultedTask_ReturnsNull() =>
        Assert.Null(await SafeCall.TryAsync<string>("c", "a", async () => { await Task.Yield(); throw new InvalidOperationException(); }));
    [Fact] public async Task TryAsync_Ok_ReturnsValue() => Assert.Equal("y", await SafeCall.TryAsync("c", "a", () => Task.FromResult<string?>("y")));

    [Fact]
    public void Failure_LogsOncePerCallAndApp_WithTypeOnly()
    {
        var lines = new List<string>();
        for (int i = 0; i < 3; i++)
            SafeCall.Try<string>("GetPlaybackInfo", "ru.app", () => throw new InvalidOperationException("секретный трек"), lines.Add);
        SafeCall.Try<string>("GetPlaybackInfo", "other.app", () => throw new InvalidOperationException(), lines.Add);
        SafeCall.Try<string>("GetTimelineProperties", "ru.app", () => throw new InvalidOperationException(), lines.Add);
        Assert.Equal(3, lines.Count);
        Assert.Equal("media call failed GetPlaybackInfo app=ru.app InvalidOperationException", lines[0]);
        Assert.DoesNotContain("секретный", string.Join("|", lines));
    }

    [Fact]
    public async Task AsyncFailure_Logged()
    {
        var lines = new List<string>();
        await SafeCall.TryAsync<string>("TryGetMediaProperties", "ru.app", () => throw new System.Runtime.InteropServices.COMException(), lines.Add);
        Assert.Single(lines);
        Assert.Contains("COMException", lines[0]);
    }

    [Fact]
    public void Success_NoLog()
    {
        var lines = new List<string>();
        SafeCall.Try("c", "a", () => "ok", lines.Add);
        Assert.Empty(lines);
    }
}
