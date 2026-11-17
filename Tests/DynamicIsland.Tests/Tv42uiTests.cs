using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-42ui: заряд Bluetooth-устройств строкой на главном экране.</summary>
public class Tv42uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Fact]
    public void Format_ShowsNameAndPercent_JoinedByDot()
    {
        var s = BtView.Format(new[] { new BtDevice("A", "Buds", 55), new BtDevice("B", "WH", 80) });
        Assert.Equal("Buds 55% · WH 80%", s);
    }

    [Fact]
    public void Format_SkipsUnknownPercent_NullWhenNothingToShow()
    {
        Assert.Null(BtView.Format(new BtDevice[0]));
        Assert.Null(BtView.Format(new[] { new BtDevice("A", "Buds", null) }));
        Assert.Equal("WH 80%", BtView.Format(new[] { new BtDevice("A", "Buds", null), new BtDevice("B", "WH", 80) }));
        Assert.Null(BtView.Format(new[] { new BtDevice("A", "Buds", 140) })); // мусор не рисуем
    }

    [Fact]
    public void Format_LimitsCountAndNameLength()
    {
        var many = Enumerable.Range(0, 5).Select(i => new BtDevice("" + i, "D" + i, 10 * i + 10)).ToArray();
        Assert.Equal(BtView.MaxDevices, BtView.Format(many)!.Split(" · ").Length);
        var s = BtView.Format(new[] { new BtDevice("A", "Очень длинное название наушников", 50) })!;
        Assert.Equal("Очень длинное " .Substring(0, 13) + "… 50%", s);
        Assert.Equal("Bluetooth 50%", BtView.Format(new[] { new BtDevice("A", "  ", 50) }));
    }

    [Fact]
    public void Window_NoTimers_UpdatedWithClockAndEvent()
    {
        var s = Src("UI", "IslandWindow.Bt.cs");
        Assert.DoesNotContain("DispatcherTimer", s);
        Assert.Contains("bt.Changed += OnBtChanged", s);
        Assert.Contains("catch (Exception ex)", s);
        var w = Src("UI", "IslandWindow.xaml.cs");
        Assert.Contains("UpdateBt();", w);
        // не на каждом тике часов: UpdateClock (он тикает раз в секунду) строку не трогает
        var clock = w.Substring(w.IndexOf("private void UpdateClock()"), 400);
        Assert.DoesNotContain("UpdateBt", clock);
        Assert.Contains("_island.AttachBt(_btBattery)", Src("App.xaml.cs"));
    }
}
