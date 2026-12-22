using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv109CoverSizeTests
{
    private static byte[] Png(int w, int h)
    {
        var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, new byte[w * h], w);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    [Fact] public void NormalCover_Allowed() => Assert.True(MediaService.CoverSizeAllowed(Png(300, 300)));
    [Fact] public void TallStrip_Refused() => Assert.False(MediaService.CoverSizeAllowed(Png(1, 30000)));
    [Fact] public void WideStrip_Refused() => Assert.False(MediaService.CoverSizeAllowed(Png(30000, 1)));
    [Fact] public void Garbage_Refused() => Assert.False(MediaService.CoverSizeAllowed(new byte[] { 1, 2, 3 }));
    [Fact] public void Huge_Refused() => Assert.False(MediaService.CoverSizeAllowed(new byte[MediaService.MaxCoverBytes + 1]));
}

public class Tv109DecodeSizeTests
{
    private static byte[] Png(int w, int h)
    {
        var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, new byte[w * h], w);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    [Theory]
    [InlineData(1, 4096)]
    [InlineData(4096, 1)]
    [InlineData(2, 4000)]
    [InlineData(4000, 3)]
    [InlineData(300, 300)]
    [InlineData(500, 250)]
    [InlineData(64, 64)]
    public void Decoded_IsNotLargerThan128_OnBothSides(int w, int h)
    {
        var bmp = MediaService.DecodeCover(Png(w, h));
        Assert.NotNull(bmp);
        Assert.True(bmp!.PixelWidth <= MediaService.CoverDecodeSide, $"w={bmp.PixelWidth}");
        Assert.True(bmp.PixelHeight <= MediaService.CoverDecodeSide, $"h={bmp.PixelHeight}");
    }

    [Fact] public void TooBig_IsNull() => Assert.Null(MediaService.DecodeCover(Png(1, 30000)));
}
