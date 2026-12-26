using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class RadioTogglesTests
{
    [Fact]
    public void Starts_Unavailable()
    {
        var t = new RadioToggles();
        Assert.False(t.CanToggle(RadioKind.WiFi));
        Assert.Null(t.TargetOn(RadioKind.Bluetooth));
    }

    [Fact]
    public void Target_Is_Opposite_Of_Current()
    {
        var t = new RadioToggles();
        t.Update(RadioKind.WiFi, new RadioState(true, true, true));
        Assert.Equal(false, t.TargetOn(RadioKind.WiFi));
        t.Update(RadioKind.WiFi, new RadioState(true, true, false));
        Assert.Equal(true, t.TargetOn(RadioKind.WiFi));
    }

    [Fact]
    public void Kinds_Are_Independent()
    {
        var t = new RadioToggles();
        t.Update(RadioKind.WiFi, new RadioState(true, true, true));
        Assert.False(t.Get(RadioKind.Bluetooth).On);
        Assert.True(t.Get(RadioKind.WiFi).On);
    }

    [Fact]
    public void Event_Only_On_Real_Change()
    {
        var t = new RadioToggles();
        int n = 0; t.Changed += (_, _) => n++;
        var s = new RadioState(true, true, true);
        Assert.True(t.Update(RadioKind.Bluetooth, s));
        Assert.False(t.Update(RadioKind.Bluetooth, s));
        Assert.Equal(1, n);
    }

    [Fact]
    public void Denied_Radio_Is_Unavailable_And_Never_On()
    {
        var t = new RadioToggles();
        t.Update(RadioKind.WiFi, RadioToggles.FromAccess(RadioAccessResult.Denied, true));
        Assert.True(t.Get(RadioKind.WiFi).Present);
        Assert.False(t.CanToggle(RadioKind.WiFi));
        Assert.False(t.Get(RadioKind.WiFi).On);
        Assert.Null(t.TargetOn(RadioKind.WiFi));
    }

    [Fact]
    public void Missing_Radio_Cannot_Toggle_Even_If_Flags_Say_Available()
    {
        var t = new RadioToggles();
        t.Update(RadioKind.Bluetooth, new RadioState(false, true, true));
        Assert.False(t.CanToggle(RadioKind.Bluetooth));
        Assert.False(t.Get(RadioKind.Bluetooth).On);
    }

    [Fact]
    public void Allowed_Access_Keeps_On_State()
    {
        var s = RadioToggles.FromAccess(RadioAccessResult.Allowed, true);
        Assert.True(s.Available && s.On && s.Present);
    }
}
