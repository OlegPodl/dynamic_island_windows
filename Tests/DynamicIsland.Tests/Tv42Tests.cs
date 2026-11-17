using System;
using System.Linq;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv42Tests
{
    [Theory]
    [InlineData(@"BTHENUM\DEV_AFE833A5ABFA\7&AF82EBE&0&BLUETOOTHDEVICE_AFE833A5ABFA", "AFE833A5ABFA")]
    [InlineData(@"BTHENUM\{0000111e-0000-1000-8000-00805f9b34fb}_HCIBYPASS_LOCALMFG&0002\7&AF82EBE&0&4873CBC6FCB5_C00000000", "4873CBC6FCB5")]
    [InlineData(@"BTHENUM\{0000111e-0000-1000-8000-00805f9b34fb}_HCIBYPASS_VID&0001004C_PID&200E\7&AF82EBE&0&C69A924521E2_C00000000", "C69A924521E2")]
    [InlineData(@"bthenum\dev_afe833a5abfa\x", "AFE833A5ABFA")]
    public void Address_FromInstanceId(string id, string expected) => Assert.Equal(expected, BtAddress.FromInstanceId(id));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"USB\VID_054C&PID_09CC\5&1234")]
    [InlineData(@"BTHENUM\DEV_SHORT\x")]
    public void Address_Missing_IsNull(string? id) => Assert.Null(BtAddress.FromInstanceId(id));

    [Fact]
    public void Address_FromUlong_PadsAndUppercases() => Assert.Equal("00AB12CD34EF", BtAddress.FromUlong(0xAB12CD34EF));

    [Fact]
    public void Connect_ReturnsCachedPercent_ConnectedListShowsIt()
    {
        var b = new BtBatteryBook();
        b.SetPercent("A", 90);                         // PnP прислал заряд до подключения
        Assert.Equal(90, b.Connect("A", "Buds"));
        Assert.Null(b.Connect("B", "Колонка"));
        var d = b.Connected();
        Assert.Equal(new[] { "Buds", "Колонка" }, d.Select(x => x.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(90, d.Single(x => x.Name == "Buds").Percent);
        Assert.Null(d.Single(x => x.Name == "Колонка").Percent);
    }

    [Fact]
    public void SetPercent_NotConnected_NoEvents_ButRemembered()
    {
        var b = new BtBatteryBook();
        Assert.Empty(b.SetPercent("A", 15));
        Assert.Equal(15, b.PercentOf("A"));
    }

    [Fact]
    public void SetPercent_ChangedOnlyOnChange_LowOnceThenRearmed()
    {
        var b = new BtBatteryBook();
        b.Connect("A", "Buds");
        var e1 = b.SetPercent("A", 40);
        Assert.Equal(new[] { BtBatteryEventKind.Changed }, e1.Select(e => e.Kind).ToArray());
        Assert.Empty(b.SetPercent("A", 40));                                   // то же значение
        var e2 = b.SetPercent("A", 20);                                        // 20% — Changed + Low
        Assert.Equal(new[] { BtBatteryEventKind.Changed, BtBatteryEventKind.Low }, e2.Select(e => e.Kind).ToArray());
        Assert.DoesNotContain(b.SetPercent("A", 19), e => e.Kind == BtBatteryEventKind.Low); // второй раз Low не шлём
        b.SetPercent("A", 30);                                                 // гистерезис: 30 > 25, вооружено
        Assert.Contains(b.SetPercent("A", 18), e => e.Kind == BtBatteryEventKind.Low);
    }

    [Fact]
    public void Connect_AlreadyLow_DoesNotAlertSeparately()
    {
        var b = new BtBatteryBook();
        b.SetPercent("A", 10);
        b.Connect("A", "Buds");                                                // в «подключено» процент уже виден
        Assert.DoesNotContain(b.SetPercent("A", 9), e => e.Kind == BtBatteryEventKind.Low);
    }

    [Fact]
    public void Disconnect_RemovesFromList_AndStopsEvents()
    {
        var b = new BtBatteryBook();
        b.Connect("A", "Buds");
        b.Disconnect("A");
        Assert.Empty(b.Connected());
        Assert.Empty(b.SetPercent("A", 50));
    }

    [Fact]
    public void Percent_IsClamped()
    {
        var b = new BtBatteryBook();
        b.Connect("A", "x");
        Assert.Equal(100, b.SetPercent("A", 250)[0].Percent);
    }

    [Fact]
    public void Texts_IncludePercent_AndFallbackName()
    {
        Assert.Equal("AirPods · 80%", BtBatteryBook.ConnectedText(" AirPods ", 80).Body);
        Assert.Equal("AirPods", BtBatteryBook.ConnectedText("AirPods", null).Body);
        Assert.Equal("Bluetooth · 20%", BtBatteryBook.LowText("  ", 20).Body);
    }

    [Fact]
    public void Book_IsThreadSafe()
    {
        var b = new BtBatteryBook();
        System.Threading.Tasks.Parallel.For(0, 20000, i =>
        {
            var a = "D" + (i % 20);
            b.Connect(a, "n"); b.SetPercent(a, i % 100); b.Connected(); b.Disconnect("D" + ((i + 3) % 20));
        });
        Assert.True(b.Connected().Count <= 20);
    }
}
