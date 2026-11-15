using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class ScreenStackTests
{
    [Fact]
    public void Starts_OnMain_WithoutBack()
    {
        var s = new ScreenStack();
        Assert.Equal(IslandScreen.Main, s.Current);
        Assert.False(s.CanGoBack);
        Assert.False(s.Back());
    }

    [Fact]
    public void Open_ThenBack_ReturnsToMain()
    {
        var s = new ScreenStack();
        s.Open(IslandScreen.NotifList);
        Assert.Equal(IslandScreen.NotifList, s.Current);
        Assert.True(s.CanGoBack);

        Assert.True(s.Back());
        Assert.Equal(IslandScreen.Main, s.Current);
        Assert.False(s.CanGoBack);
    }

    [Fact]
    public void Back_WalksStack_InReverseOrder()
    {
        var s = new ScreenStack();
        s.Open(IslandScreen.MediaList);
        s.Open(IslandScreen.AudioList);
        s.Open(IslandScreen.NotifList);

        Assert.True(s.Back());
        Assert.Equal(IslandScreen.AudioList, s.Current);
        Assert.True(s.Back());
        Assert.Equal(IslandScreen.MediaList, s.Current);
        Assert.True(s.Back());
        Assert.Equal(IslandScreen.Main, s.Current);
        Assert.False(s.Back());
    }

    [Fact]
    public void Open_SameScreenTwice_DoesNotGrow()
    {
        var s = new ScreenStack();
        s.Open(IslandScreen.AudioList);
        s.Open(IslandScreen.AudioList);
        Assert.Equal(1, s.Depth);
    }

    [Fact]
    public void Open_ScreenAlreadyBelow_UnwindsToIt()
    {
        var s = new ScreenStack();
        s.Open(IslandScreen.MediaList);
        s.Open(IslandScreen.AudioList);
        s.Open(IslandScreen.MediaList);
        Assert.Equal(IslandScreen.MediaList, s.Current);
        Assert.Equal(1, s.Depth);
    }

    [Fact]
    public void Open_Main_Resets()
    {
        var s = new ScreenStack();
        s.Open(IslandScreen.MediaList);
        s.Open(IslandScreen.NotifList);
        s.Open(IslandScreen.Main);
        Assert.Equal(IslandScreen.Main, s.Current);
        Assert.Equal(0, s.Depth);
    }

    [Fact]
    public void Remove_DropsUnavailableScreen_KeepsOthers()
    {
        var s = new ScreenStack();
        s.Open(IslandScreen.NotifList);
        s.Open(IslandScreen.MediaList);
        s.Remove(IslandScreen.MediaList);
        Assert.Equal(IslandScreen.NotifList, s.Current);
        Assert.Equal(1, s.Depth);
    }

    [Fact]
    public void Reset_ClearsEverything()
    {
        var s = new ScreenStack();
        s.Open(IslandScreen.AudioList);
        s.Reset();
        Assert.Equal(IslandScreen.Main, s.Current);
        Assert.False(s.CanGoBack);
    }
}
