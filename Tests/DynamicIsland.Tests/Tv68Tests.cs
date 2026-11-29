using System;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv68Tests
{
    [Fact]
    public void ColorRef_IsBgr()
    {
        var c = PickedColor.FromColorRef(0x00FF901E); // COLORREF: 0x00BBGGRR → R=1E G=90 B=FF
        Assert.Equal(new PickedColor(0x1E, 0x90, 0xFF), c);
        Assert.Equal("#1E90FF", c.Hex);
        Assert.Equal("rgb(30, 144, 255)", c.Rgb);
    }

    [Theory]
    [InlineData(0, 0, 0, "#000000", true)]
    [InlineData(255, 255, 255, "#FFFFFF", false)]
    [InlineData(10, 11, 12, "#0A0B0C", true)]
    [InlineData(255, 255, 0, "#FFFF00", false)]
    public void Hex_PaddedUpper_AndDarkness(byte r, byte g, byte b, string hex, bool dark)
    {
        var c = new PickedColor(r, g, b);
        Assert.Equal(hex, c.Hex);
        Assert.Equal(dark, c.IsDark);
    }

    [Fact]
    public void Pick_CopiesHex()
    {
        string? copied = null;
        var got = ColorPickerService.Pick(() => new PickedColor(1, 2, 3), s => { copied = s; return true; });
        Assert.Equal("#010203", copied);
        Assert.Equal(new PickedColor(1, 2, 3), got);
    }

    [Fact]
    public void Pick_NoColor_NoClipboard()
    {
        bool touched = false;
        Assert.Null(ColorPickerService.Pick(() => null, _ => touched = true));
        Assert.False(touched);
    }

    [Fact]
    public void Pick_ClipboardBusy_Null() =>
        Assert.Null(ColorPickerService.Pick(() => new PickedColor(1, 2, 3), _ => false));

    [Fact]
    public void Screen_OffScreen_Null() => Assert.Null(ScreenPixel.At(-1_000_000, -1_000_000));
}
