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
