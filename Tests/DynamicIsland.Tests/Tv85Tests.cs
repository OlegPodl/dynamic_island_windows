using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Windows.Media.Ocr;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-85: распознавание текста с области экрана. Экран в тестах не снимаем — кадр рисуем сами.</summary>
public class Tv85Tests
{
    private static bool HasOcr => OcrEngine.AvailableRecognizerLanguages.Count > 0;

    private static Bitmap Draw(int w, int h, params string[] lines)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(b);
        g.Clear(Color.White);
        using var f = new Font("Segoe UI", 20, GraphicsUnit.Pixel);
        for (int i = 0; i < lines.Length; i++) g.DrawString(lines[i], f, Brushes.Black, 8, 8 + i * 40);
        return b;
    }

    [Theory]
    [InlineData(0, 10, false)]
    [InlineData(10, -1, false)]
    [InlineData(1, 1, true)]
    [InlineData(8000, 5000, true)]
    [InlineData(8000, 5001, false)]
    [InlineData(100000, 100000, false)]
    public void Size(int w, int h, bool ok) => Assert.Equal(ok, ScreenTextRules.IsValidSize(w, h));

    [Theory]
    [InlineData(600, 90, 10000, 2)]
    [InlineData(2000, 1000, 10000, 2)]
    [InlineData(2000, 1001, 10000, 1)]
    [InlineData(5001, 10, 10000, 1)]
    public void Upscale(int w, int h, int max, int scale) => Assert.Equal(scale, ScreenTextRules.Scale(w, h, max));

    [Fact]
    public void Language_RussianFirst_ThenProfile_ThenAny()
    {
        Assert.Equal("ru", ScreenTextRules.PickLanguage(new[] { "en-US", "ru" }, "en-US"));
        Assert.Equal("ru-RU", ScreenTextRules.PickLanguage(new[] { "en-US", "ru-RU" }, null));
        Assert.Equal("de-DE", ScreenTextRules.PickLanguage(new[] { "en-US", "de-DE" }, "de-DE"));
        Assert.Equal("en-US", ScreenTextRules.PickLanguage(new[] { "en-US" }, "fr-FR"));
        Assert.Null(ScreenTextRules.PickLanguage(Array.Empty<string>(), null));
    }

    [Fact]
    public void Lines_JoinedOnePerLine_EmptyIsNoText()
    {
        Assert.Equal(new ScreenTextResult(ScreenTextStatus.Ok, "a b\r\nc"), ScreenTextRules.FromLines(new[] { " a b ", "  ", "c" }));
        Assert.Equal(ScreenTextResult.Of(ScreenTextStatus.NoText), ScreenTextRules.FromLines(new[] { " " }));
    }

    [Fact]
    public async Task Recognize_DrawnText_TwoLines()
    {
        if (!HasOcr) return; // языков распознавания нет — судить нечем
        var area = new Rectangle(-100, 5, 500, 100);
        Rectangle asked = default;
        var r = await ScreenTextService.RecognizeAsync(area, a => { asked = a; return Draw(a.Width, a.Height, "hello island", "second line 2026"); });
        Assert.Equal(area, asked);
        Assert.Equal(ScreenTextStatus.Ok, r.Status);
        var lines = r.Text.Split("\r\n");
        Assert.Equal(2, lines.Length);
        Assert.Contains("island", lines[0]);
        Assert.Contains("2026", lines[1]);
    }

    [Fact]
    public async Task Recognize_Blank_NoText()
    {
        if (!HasOcr) return;
        var r = await ScreenTextService.RecognizeAsync(new Rectangle(0, 0, 200, 100), a => Draw(a.Width, a.Height));
        Assert.Equal(ScreenTextResult.Of(ScreenTextStatus.NoText), r);
    }

    [Fact]
    public async Task Recognize_BadSize_Failed_NoCapture()
    {
        int shots = 0;
        var r = await ScreenTextService.RecognizeAsync(new Rectangle(0, 0, 0, 10), _ => { shots++; return new Bitmap(1, 1); });
        Assert.Equal(ScreenTextStatus.Failed, r.Status);
        Assert.Equal(0, shots);
    }

    [Fact]
    public async Task Recognize_CaptureFails_Failed_LogsTypeOnly()
    {
        if (!HasOcr) return;
        var secret = "tv85-secret-" + Guid.NewGuid().ToString("N");
        var r = await ScreenTextService.RecognizeAsync(new Rectangle(0, 0, 10, 10), _ => throw new InvalidOperationException(secret));
        Assert.Equal(ScreenTextResult.Of(ScreenTextStatus.Failed), r);
        Assert.Contains("screen text failed: InvalidOperationException", TestLog.ReadAll());
        Assert.DoesNotContain(secret, TestLog.ReadAll());
    }

    [Fact]
    public async Task Recognize_ReleasesMemory_EvenAfterSmallFrameAndFailure()
    {
        if (!HasOcr) return;
        int before = ScreenTextService.Releases;
        await ScreenTextService.RecognizeAsync(new Rectangle(0, 0, 40, 20), a => Draw(a.Width, a.Height));
        await ScreenTextService.RecognizeAsync(new Rectangle(0, 0, 40, 20), _ => throw new InvalidOperationException());
        Assert.Equal(before + 2, ScreenTextService.Releases);
    }

    [Fact]
    public async Task Recognize_Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            cts.Cancel();
            await ScreenTextService.RecognizeAsync(new Rectangle(0, 0, 10, 10), _ => new Bitmap(10, 10), cts.Token);
        });
    }

    [Fact]
    public async Task Recognize_NeverWritesTextToLog()
    {
        if (!HasOcr) return;
        var r = await ScreenTextService.RecognizeAsync(new Rectangle(0, 0, 500, 60), a => Draw(a.Width, a.Height, "quick brown password"));
        Assert.Contains("brown password", r.Text);
        Assert.DoesNotContain("brown password", TestLog.ReadAll());
    }
}
