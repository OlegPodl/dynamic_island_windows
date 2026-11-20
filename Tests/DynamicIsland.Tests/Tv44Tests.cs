using DynamicIsland.Interop;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv44Tests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Toggle_WritesOppositeOfCurrent(bool current, bool expected)
    {
        bool? written = null;
        var r = EndpointVolume.ToggleCore(() => current, m => { written = m; return 0; });
        Assert.Equal(expected, r);
        Assert.Equal(expected, written);
    }

    [Fact]
    public void Toggle_ReadFails_NoWrite()
    {
        bool called = false;
        Assert.Null(EndpointVolume.ToggleCore(() => null, _ => { called = true; return 0; }));
        Assert.False(called);
    }

    [Fact]
    public void Toggle_WriteFails_ReturnsNull() =>
        Assert.Null(EndpointVolume.ToggleCore(() => false, _ => unchecked((int)0x80004005)));

    [Fact]
    public void Toggle_NoDevice_ReturnsNull()
    {
        using var ev = new EndpointVolume();
        Assert.Null(ev.ToggleMute());
    }
}
