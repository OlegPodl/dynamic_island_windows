using System;
using System.Linq;
using System.Runtime.InteropServices;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv40Tests
{
    private static PowerAlertKind[] Kinds(System.Collections.Generic.IReadOnlyList<PowerAlert> a) => a.Select(x => x.Kind).ToArray();

    [Fact]
    public void Baseline_IsSilent()
    {
        var t = new PowerAlertTracker();
        t.Baseline(15, onAc: false); // уже разряжен при старте
        Assert.Empty(t.Update(14, null));
        Assert.Empty(t.Update(null, false));
    }

    [Fact]
    public void ChargingStarted_AndStopped_AreReportedOnce()
    {
        var t = new PowerAlertTracker();
        t.Baseline(60, false);
        Assert.Equal(new[] { PowerAlertKind.ChargingStarted }, Kinds(t.Update(null, true)));
        Assert.Empty(t.Update(null, true));                               // повтор того же состояния
        Assert.Equal(new[] { PowerAlertKind.ChargingStopped }, Kinds(t.Update(null, false)));
    }

    [Fact]
    public void Low_FiresOnceAtTwentyOnBattery()
    {
        var t = new PowerAlertTracker();
        t.Baseline(30, false);
        Assert.Empty(t.Update(21, null));
        Assert.Equal(new[] { PowerAlertKind.Low }, Kinds(t.Update(20, null)));
        Assert.Empty(t.Update(19, null));
        Assert.Empty(t.Update(18, null));
    }

    [Fact]
    public void Critical_FiresOnceAtTen_AndSkipsLowIfJumpedDirectly()
    {
        var t = new PowerAlertTracker();
        t.Baseline(30, false);
        Assert.Equal(new[] { PowerAlertKind.Critical }, Kinds(t.Update(9, null))); // прыжок: только «критический»
        Assert.Empty(t.Update(8, null));
    }

    [Fact]
    public void Low_NotRepeated_ByFlutterAroundTwenty_ButRearmedAboveReset()
    {
        var t = new PowerAlertTracker();
        t.Baseline(30, false);
        t.Update(20, null);
        Assert.Empty(t.Update(22, null));    // 22 ≤ 25: гистерезис, флаг не сброшен
        Assert.Empty(t.Update(20, null));
        t.Update(60, null);                  // выше 25 — снова вооружено
        Assert.Equal(new[] { PowerAlertKind.Low }, Kinds(t.Update(20, null)));
    }

    [Fact]
    public void NoLowAlert_WhileCharging()
    {
        var t = new PowerAlertTracker();
        t.Baseline(50, true);
        Assert.Empty(t.Update(15, null));
    }

    [Fact]
    public void PlugIn_RearmsLowAlert()
    {
        var t = new PowerAlertTracker();
        t.Baseline(30, false);
        t.Update(20, null);
        t.Update(null, true);                // воткнули
        t.Update(null, false);               // вынули
        Assert.Equal(new[] { PowerAlertKind.Low }, Kinds(t.Update(19, null)));
    }

    [Fact]
    public void UpdateBeforeBaseline_DoesNotAlert() => Assert.Empty(new PowerAlertTracker().Update(5, false));

    [Fact]
    public void Critical_IsHighPriority_OthersNormal()
    {
        Assert.Equal(IslandPriority.High, PowerAlertTracker.Text(new(PowerAlertKind.Critical, 9)).Priority);
        Assert.Equal(IslandPriority.Normal, PowerAlertTracker.Text(new(PowerAlertKind.Low, 20)).Priority);
        Assert.Contains("20", PowerAlertTracker.Text(new(PowerAlertKind.Low, 20)).Body);
    }

    [Fact]
    public void Bluetooth_InitialEnumeration_IsNotAnEvent()
    {
        var f = new DeviceConnectFilter();
        Assert.False(f.Added("a"));          // уже подключено при старте
        f.Seal();
        Assert.False(f.Added("a"));          // повтор
        Assert.True(f.Added("b"));           // новое подключение
        f.Removed("b");
        Assert.True(f.Added("b"));           // переподключение
    }

    [Fact]
    public void Bluetooth_Text_FallsBackWhenNameEmpty()
    {
        Assert.Equal("Bluetooth", DeviceConnectFilter.Text("  ").Body);
        Assert.Equal("AirPods", DeviceConnectFilter.Text(" AirPods ").Body);
    }

    [Fact]
    public void PowerSettings_Interprets()
    {
        Assert.Equal((55, (bool?)null), PowerSettings.Interpret(PowerSettings.BatteryPercent, 55));
        Assert.Equal(((int?)null, (bool?)true), PowerSettings.Interpret(PowerSettings.AcDcSource, 0));
        Assert.Equal(((int?)null, (bool?)false), PowerSettings.Interpret(PowerSettings.AcDcSource, 1));
        Assert.Equal(((int?)null, (bool?)true), PowerSettings.Interpret(PowerSettings.AcDcSource, 2)); // ИБП считаем сетью
        Assert.Equal(((int?)null, (bool?)null), PowerSettings.Interpret(PowerSettings.MonitorBrightness, 50));
    }

    [Fact] // Системные GUID настроек питания не должны разъехаться (взяты из документации Windows)
    public void PowerGuids_AreTheDocumentedOnes()
    {
        Assert.Equal(new Guid("A7AD8041-B45A-4CAE-87A3-EECBB468A9E1"), PowerSettings.BatteryPercent);
        Assert.Equal(new Guid("5D3E9A59-E9D5-4B00-A6BD-FF34FF516548"), PowerSettings.AcDcSource);
    }

    [Fact] // чужой процесс может прислать WM_POWERBROADCAST с мусорным lParam: не падаем, а отказываем
    public void PowerSettings_GarbagePointer_IsRejectedNotCrashed()
    {
        Assert.False(PowerSettings.TryParse(0x0218, new IntPtr(0x8013), new IntPtr(0x10), out _, out _));
        Assert.False(PowerSettings.TryParse(0x0218, new IntPtr(0x8013), new IntPtr(unchecked((long)0xDEAD_BEEF_0000)), out _, out _));
    }

    [Fact] // DisplayPower: мусорный указатель не роняет, корректное сообщение разбирается
    public void DisplayPower_GarbagePointer_IsRejected_AndRealMessageParsed()
    {
        Assert.Null(DisplayPower.TryParse(0x0218, new IntPtr(0x8013), new IntPtr(0x10)));
        var p = Make(new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47"), 4, 1);
        try { Assert.True(DisplayPower.TryParse(0x0218, new IntPtr(0x8013), p)); }
        finally { Marshal.FreeHGlobal(p); }
    }

    [Fact] // DeviceConnectFilter зовут из потоков пула: параллельные Added/Removed не ломают HashSet
    public void DeviceConnectFilter_IsThreadSafe()
    {
        var f = new DeviceConnectFilter(); f.Seal();
        System.Threading.Tasks.Parallel.For(0, 20000, i => { f.Added("d" + (i % 50)); f.Removed("d" + ((i + 7) % 50)); });
        Assert.True(f.Added("fresh-device"));
    }

    private static IntPtr Make(Guid g, int len, int value)
    {
        var p = Marshal.AllocHGlobal(24);
        Marshal.StructureToPtr(g, p, false);
        Marshal.WriteInt32(p, 16, len);
        Marshal.WriteInt32(p, 20, value);
        return p;
    }

    [Fact]
    public void Setting_ShowPowerAlerts_DefaultsOn() => Assert.True(new AppSettings().ShowPowerAlerts);
}
