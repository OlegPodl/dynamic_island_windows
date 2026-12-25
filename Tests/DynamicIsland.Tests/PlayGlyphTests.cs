using System.Windows.Media;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class PlayGlyphTests
{
    [Theory]
    [InlineData(0xFF, 0xFF, 0xFF, 0x10)] // белый круг — тёмный значок
    [InlineData(0xFF, 0xD6, 0x0A, 0x10)] // жёлтый
    [InlineData(0x64, 0xD2, 0xFF, 0x10)] // голубой
    [InlineData(0x00, 0x00, 0x00, 0xFF)] // чёрный круг — белый значок
    [InlineData(0x20, 0x20, 0x60, 0xFF)] // тёмно-синий
    public void GlyphContrastsWithCircle(byte r, byte g, byte b, byte glyph)
    {
        var c = PlayGlyph.For(r, g, b);
        Assert.Equal(glyph, c.R);
    }

    [Fact]
    public void EveryPreset_GlyphReadable()
    {
        foreach (var t in PillThemes.Presets)
        {
            var g = PlayGlyph.For(t.TextR, t.TextG, t.TextB);
            Assert.True(CoverAccent.Contrast(CoverAccent.Luminance(t.TextR, t.TextG, t.TextB), CoverAccent.Luminance(g.R, g.G, g.B)) >= 4.5, t.Name);
        }
    }
}
