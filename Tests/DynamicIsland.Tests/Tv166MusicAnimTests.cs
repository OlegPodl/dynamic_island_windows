using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv166MusicAnimTests
{
    [Theory]
    [InlineData(true, true, true, false, false, true)]
    [InlineData(false, true, true, false, false, false)] // выключатель
    [InlineData(true, false, true, false, false, false)] // не играет
    [InlineData(true, true, false, false, false, false)] // плеера хаба нет на экране
    [InlineData(true, true, true, true, false, false)]   // окно спит
    [InlineData(true, true, true, false, true, false)]   // системное «без анимаций»
    public void ShouldBreathe_Table(bool en, bool play, bool vis, bool dorm, bool instant, bool exp)
        => Assert.Equal(exp, MusicAnim.ShouldBreathe(en, play, vis, dorm, instant));

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void CoverBackground_NeedsSwitchAndCover(bool en, bool cover, bool exp)
        => Assert.Equal(exp, MusicAnim.ShowCoverBackground(en, cover));

    [Theory]
    [InlineData(300, 300, 16, 16)]
    [InlineData(640, 320, 16, 8)]
    [InlineData(100, 400, 4, 16)]
    [InlineData(1, 1000, 1, 16)]
    [InlineData(0, 10, 1, 1)]
    public void BlurSize_LongSideIs16(int w, int h, int ew, int eh)
        => Assert.Equal((ew, eh), MusicAnim.BlurSize(w, h));

    [Fact]
    public void EqBars_NoLevel_Null_ElseBoundedAndDistinct()
    {
        Assert.Null(MusicAnim.EqBars(-1));
        Assert.Null(MusicAnim.EqBars(double.NaN));
        var silent = MusicAnim.EqBars(0)!;
        Assert.All(silent, v => Assert.Equal(0.2, v, 6));
        var loud = MusicAnim.EqBars(5)!; // выше 1 прижимается
        Assert.All(loud, v => Assert.InRange(v, 0.2, 1.0));
        var mid = MusicAnim.EqBars(0.5)!;
        Assert.True(mid[1] > mid[2]); // у полосок разные веса — не строем
    }

    [Fact]
    public void NoAudioLevel_StubHasNoLevel() => Assert.Null(MusicAnim.EqBars(new NoAudioLevel().Level));

    [Fact]
    public void MusicAnimations_DefaultOn() => Assert.True(new AppSettings().MusicAnimations);

    [Fact]
    public void LevelNorm_QuietPlayerStillMovesBars()
    {
        var n = new LevelNorm();
        double last = 0;
        for (int i = 0; i < 50; i++) last = n.Next(0.06);   // тихий пик (Яндекс Музыка при громкости 1,0)
        Assert.True(last > 0.9, $"{last}");                 // нормировка по недавнему максимуму поднимает до ~1
        Assert.Equal(0, n.Next(0.003));                     // тишина остаётся тишиной
        Assert.Equal(-1, n.Next(-1));
        Assert.Equal(-1, n.Next(double.NaN));
    }

    [Fact]
    public void LevelNorm_LouderPeakRescales_AndBounded()
    {
        var n = new LevelNorm();
        n.Next(0.06);
        double v = n.Next(0.5);                             // громче прежнего максимума — не выше 1
        Assert.InRange(v, 0.99, 1.0);
        double soft = n.Next(0.06);                         // после громкого тихий — заметно ниже
        Assert.InRange(soft, 0.0, 0.5);   // TV-182: контраст вокруг среднего — после громкого тихий ещё ниже
    }

    [Fact]
    public void Breath_IsShortAndLowFps_NotForever()
    {
        Assert.InRange(MusicAnim.BreathRunSeconds, 1, 10);   // замер: бесконечное дыхание в хабе ×2,2 CPU
        Assert.InRange(MusicAnim.BreathFps, 1, 6);
        var src = System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "UI", "IslandWindow.MusicAnim.cs"));
        Assert.DoesNotContain("RepeatBehavior.Forever", src);
    }

    private static string FindRoot()
    {
        var d = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (d != null && !System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "DynamicIsland.csproj"))) d = d.Parent;
        return d!.FullName;
    }

    [Fact]
    public void QuantizedBars_SmallJitterIsSame_RealChangeIsNot()
    {
        var a = MusicAnim.QuantizeBars(new[] { 0.50, 0.62, 0.30, 0.80 });
        var jitter = MusicAnim.QuantizeBars(new[] { 0.51, 0.61, 0.31, 0.79 });
        var moved = MusicAnim.QuantizeBars(new[] { 0.70, 0.62, 0.30, 0.80 });
        Assert.True(MusicAnim.SameBars(a, jitter));
        Assert.False(MusicAnim.SameBars(a, moved));
        Assert.False(MusicAnim.SameBars(null, a));
    }
}
