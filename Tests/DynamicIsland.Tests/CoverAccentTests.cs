using System;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-25: цвет пилюли от обложки — читаемость и поведение на серых/пустых обложках.</summary>
public class CoverAccentTests
{
    private static byte[] Solid(byte r, byte g, byte b, byte a = 255, int pixels = 256)
    {
        var buf = new byte[pixels * 4];
        for (int i = 0; i < pixels; i++) { buf[i * 4] = b; buf[i * 4 + 1] = g; buf[i * 4 + 2] = r; buf[i * 4 + 3] = a; }
        return buf;
    }

    [Fact]
    public void RedCover_GivesReddishTone()
    {
        var a = CoverAccent.Compute(Solid(220, 30, 30));
        Assert.NotNull(a);
        Assert.True(a!.Value.BgR > a.Value.BgG && a.Value.BgR > a.Value.BgB);
        Assert.True(a.Value.HiR > a.Value.HiG && a.Value.HiR > a.Value.HiB);
    }

    [Theory]
    [InlineData(128, 128, 128)] // серая
    [InlineData(0, 0, 0)]       // чёрная
    [InlineData(255, 255, 255)] // белая
    [InlineData(140, 128, 128)] // почти серая
    public void NeutralCover_NoAccent(byte r, byte g, byte b) =>
        Assert.Null(CoverAccent.Compute(Solid(r, g, b)));

    [Fact]
    public void EmptyOrTransparent_NoAccent()
    {
        Assert.Null(CoverAccent.Compute(ReadOnlySpan<byte>.Empty));
        Assert.Null(CoverAccent.Compute(Solid(220, 30, 30, a: 0)));
    }

    [Fact]
    public void Readability_AnyHue_WhiteTextOnBackground_AndAccentOnBackground()
    {
        for (int hue = 0; hue < 360; hue += 5)
        {
            var (r, g, b) = CoverAccent.FromHsl(hue / 360.0, 0.9, 0.5);
            var a = CoverAccent.Compute(Solid(r, g, b))!.Value;
            var bg = CoverAccent.Luminance(a.BgR, a.BgG, a.BgB);
            Assert.True(CoverAccent.Contrast(1.0, bg) >= 7, $"белый на фоне, оттенок {hue}");
            Assert.True(CoverAccent.Contrast(CoverAccent.Luminance(a.HiR, a.HiG, a.HiB), bg) >= 4.5, $"акцент на фоне, оттенок {hue}");
        }
    }

    [Fact]
    public void ColorfulDominates_GrayBackgroundIgnored()
    {
        // три четверти — серый фон обложки, четверть — синий: акцент синий
        var buf = new byte[256 * 4];
        for (int i = 0; i < 256; i++)
        {
            bool blue = i < 64;
            buf[i * 4] = (byte)(blue ? 230 : 120); buf[i * 4 + 1] = (byte)(blue ? 60 : 120); buf[i * 4 + 2] = (byte)(blue ? 30 : 120); buf[i * 4 + 3] = 255;
        }
        var a = CoverAccent.Compute(buf)!.Value;
        Assert.True(a.HiB > a.HiR);
    }
}
