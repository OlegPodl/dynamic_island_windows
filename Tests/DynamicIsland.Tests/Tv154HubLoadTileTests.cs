using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv154HubLoadTileTests
{
    [Fact]
    public void HubRam_ShowsGigabytes_NotPercent()
    {
        long gb = 1073741824;
        var t = MonitorView.HubRam((long)(6.9 * gb), (long)(15.9 * gb));
        Assert.Contains("ГБ", t);
        Assert.DoesNotContain("%", t);
        Assert.StartsWith("ОЗУ 6,9 ГБ из 15,9 ГБ", t);
    }

    [Fact]
    public void HubCpuLine_ShowsGhz()
    {
        Assert.Equal("ЦП 3,6 ГГц", MonitorView.HubCpuLine(3600));
        Assert.Equal("ЦП 4,0 ГГц", MonitorView.HubCpuLine(3960));
        Assert.Equal("ЦП …", MonitorView.HubCpuLine(0));
    }

    [Fact]
    public void CpuMhz_IsBaseTimesPerformance()
    {
        Assert.Equal(2300, SystemMonitorMath.CpuMhz(2300, 100));
        Assert.Equal(3450, SystemMonitorMath.CpuMhz(2300, 150));
        Assert.Equal(1150, SystemMonitorMath.CpuMhz(2300, 50));
        Assert.Equal(0, SystemMonitorMath.CpuMhz(0, 100));
        Assert.Equal(0, SystemMonitorMath.CpuMhz(2300, 0));
        Assert.Equal(0, SystemMonitorMath.CpuMhz(2300, double.NaN));
        Assert.Equal(13800, SystemMonitorMath.CpuMhz(2300, 9999));
    }

    [Fact]
    public void RingArc_0_50_100()
    {
        var z = MonitorView.RingArc(0, 19, 19, 16);
        Assert.True(z.Empty); Assert.False(z.Full);
        var h = MonitorView.RingArc(50, 19, 19, 16); // половина: низ кольца
        Assert.Equal(19, h.X, 6); Assert.Equal(35, h.Y, 6); Assert.False(h.Large);
        var q = MonitorView.RingArc(25, 19, 19, 16); // четверть: 3 часа
        Assert.Equal(35, q.X, 6); Assert.Equal(19, q.Y, 6); Assert.False(q.Large);
        var t = MonitorView.RingArc(75, 19, 19, 16);
        Assert.Equal(3, t.X, 6); Assert.True(t.Large);
        var f = MonitorView.RingArc(100, 19, 19, 16);
        Assert.True(f.Full); Assert.True(f.Large); Assert.False(f.Empty);
        Assert.False(MonitorView.RingArc(double.NaN, 19, 19, 16).Full);
        Assert.True(MonitorView.RingArc(250, 19, 19, 16).Full);
    }

    [Fact]
    public void Xaml_HubLoadTile_HasBlueCpuAndRedGpuRings()
    {
        var dir = System.AppContext.BaseDirectory;
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "UI", "IslandWindow.xaml")))
            dir = System.IO.Path.GetDirectoryName(dir);
        var x = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!, "UI", "IslandWindow.xaml"));
        var tile = x.Substring(x.IndexOf("x:Name=\"HubLoadTile\"", System.StringComparison.Ordinal));
        tile = tile.Substring(0, tile.IndexOf("</Border>", System.StringComparison.Ordinal));
        Assert.Contains("x:Name=\"HubCpuArc\" Stroke=\"#4DA3FF\"", tile);
        Assert.Contains("x:Name=\"HubGpuArc\" Stroke=\"#FF5C5C\"", tile);
        Assert.DoesNotContain("<Ellipse Fill=", tile); // кольца, не залитые круги
        Assert.Contains("x:Name=\"HubCpuText\"", tile);
        Assert.Contains("x:Name=\"HubGpuText\"", tile);
    }

    [Theory]
    [InlineData(90, false, 68)]
    [InlineData(60, false, 38)]
    [InlineData(10, false, 20)]
    [InlineData(150, false, 82)]
    [InlineData(172, true, 82)]
    [InlineData(400, true, 82)]
    public void LoadTileLayout_RingsAlwaysFit(double width, bool wide, double rings)
    {
        var (t, w) = MonitorView.LoadTileLayout(width);
        Assert.Equal(wide, t);
        Assert.Equal(rings, w);
        if (width >= 42) Assert.True(w <= width - 22 + 0.001 || w == 20);
    }

    [Fact]
    public void HubRamShort_NoIz_SameUnitOnce()
    {
        long gb = 1073741824;
        var t = MonitorView.HubRamShort((long)(13.7 * gb), (long)(15.8 * gb));
        Assert.Equal("ОЗУ 13,7/15,8 ГБ", t);
        Assert.DoesNotContain("из", t);
    }
}
