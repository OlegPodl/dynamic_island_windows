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
    public void Xaml_HubLoadTile_HasBlueCpuAndRedGpuCircles()
    {
        var dir = System.AppContext.BaseDirectory;
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "UI", "IslandWindow.xaml")))
            dir = System.IO.Path.GetDirectoryName(dir);
        var x = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!, "UI", "IslandWindow.xaml"));
        var tile = x.Substring(x.IndexOf("x:Name=\"HubLoadTile\"", System.StringComparison.Ordinal));
        tile = tile.Substring(0, tile.IndexOf("</Border>", System.StringComparison.Ordinal));
        Assert.Contains("<Ellipse Fill=\"#4DA3FF\"", tile);
        Assert.Contains("<Ellipse Fill=\"#FF5C5C\"", tile);
        Assert.Contains("x:Name=\"HubCpuText\"", tile);
        Assert.Contains("x:Name=\"HubGpuText\"", tile);
    }
}
