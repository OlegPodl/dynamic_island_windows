using System;
using System.Threading.Tasks;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class SafeCallTests
{
    [Fact] public void Try_Throws_ReturnsNull() => Assert.Null(SafeCall.Try<string>(() => throw new InvalidOperationException()));
    [Fact] public void Try_Ok_ReturnsValue() => Assert.Equal("x", SafeCall.Try(() => "x"));
    [Fact] public async Task TryAsync_ThrowsSynchronously_ReturnsNull() =>
        Assert.Null(await SafeCall.TryAsync<string>(() => throw new System.Runtime.InteropServices.COMException()));
    [Fact] public async Task TryAsync_FaultedTask_ReturnsNull() =>
        Assert.Null(await SafeCall.TryAsync<string>(async () => { await Task.Yield(); throw new InvalidOperationException(); }));
    [Fact] public async Task TryAsync_Ok_ReturnsValue() => Assert.Equal("y", await SafeCall.TryAsync(() => Task.FromResult<string?>("y")));
}
