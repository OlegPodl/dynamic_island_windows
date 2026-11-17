using System;
using System.Runtime.InteropServices;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv39Tests
{
    [Theory]
    [InlineData(0f, 0)]
    [InlineData(0.55275f, 55)]
    [InlineData(1f, 100)]
    [InlineData(1.7f, 100)]
    [InlineData(-0.3f, 0)]
    [InlineData(float.NaN, 0)]
    public void ToPercent_ClampsAndRounds(float v, int expected) => Assert.Equal(expected, HudFilter.ToPercent(v));

    [Fact]
    public void Filter_DropsRepeats_PassesChanges()
    {
        var f = new HudFilter();
        Assert.True(f.Accept(HudKind.Volume, 40, false, out var ev));
        Assert.Equal(new HudEvent(HudKind.Volume, 40, false), ev);
        Assert.False(f.Accept(HudKind.Volume, 40, false, out _));  // тот же уровень — повтор COM-уведомления
        Assert.True(f.Accept(HudKind.Volume, 40, true, out _));     // «без звука» изменилось
        Assert.True(f.Accept(HudKind.Volume, 41, true, out _));
    }

    [Fact]
    public void Baseline_IsSilent_ButNextChangeShows()
    {
        var f = new HudFilter();
        f.Baseline(HudKind.Volume, 30, false);                       // подключились к наушникам — молча
        Assert.False(f.Accept(HudKind.Volume, 30, false, out _));
        Assert.True(f.Accept(HudKind.Volume, 31, false, out _));
    }

    [Fact] // яркость: первое (начальное) значение после регистрации — молча, дальше обычная логика
    public void Brightness_FirstValueIsSilentBaseline()
    {
        var f = new HudFilter();
        Assert.False(f.AcceptAfterBaseline(HudKind.Brightness, 100, false, out _));  // старт: «100%» не показываем
        Assert.False(f.AcceptAfterBaseline(HudKind.Brightness, 100, false, out _));  // повтор
        Assert.True(f.AcceptAfterBaseline(HudKind.Brightness, 80, false, out var ev));
        Assert.Equal(80, ev.Percent);
    }

    [Fact] // wiring: яркость идёт через baseline-метод, а не через обычный Accept
    public void Service_UsesBaselineForBrightness()
    {
        var svc = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(Here())!, "..", "..", "Services", "SystemHudService.cs")));
        Assert.Contains("AcceptAfterBaseline", svc);
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;

    [Fact]
    public void Kinds_AreIndependent()
    {
        var f = new HudFilter();
        Assert.True(f.Accept(HudKind.Volume, 50, false, out _));
        Assert.True(f.Accept(HudKind.Microphone, 50, false, out _));
        Assert.True(f.Accept(HudKind.Brightness, 50, false, out _));
        Assert.False(f.Accept(HudKind.Brightness, 50, false, out _));
    }

    [Fact]
    public void Filter_ClampsOutOfRange()
    {
        var f = new HudFilter();
        f.Accept(HudKind.Brightness, 250, false, out var ev);
        Assert.Equal(100, ev.Percent);
    }

    [Fact]
    public void Glyph_ReflectsMuteAndLevel()
    {
        Assert.Equal(HudFilter.Glyph(new(HudKind.Volume, 0, false)), HudFilter.Glyph(new(HudKind.Volume, 80, true)));
        Assert.NotEqual(HudFilter.Glyph(new(HudKind.Volume, 10, false)), HudFilter.Glyph(new(HudKind.Volume, 90, false)));
        Assert.NotEqual(HudFilter.Glyph(new(HudKind.Microphone, 50, false)), HudFilter.Glyph(new(HudKind.Microphone, 50, true)));
    }

    // POWERBROADCAST_SETTING в неуправляемой памяти: Guid | DWORD длина | DWORD значение
    private static IntPtr Make(Guid g, int len, int value)
    {
        var p = Marshal.AllocHGlobal(24);
        Marshal.StructureToPtr(g, p, false);
        Marshal.WriteInt32(p, 16, len);
        Marshal.WriteInt32(p, 20, value);
        return p;
    }

    [Fact]
    public void PowerSettings_ParsesBrightness()
    {
        var p = Make(PowerSettings.MonitorBrightness, 4, 73);
        try
        {
            Assert.True(PowerSettings.TryParse(0x0218, new IntPtr(0x8013), p, out var g, out var v));
            Assert.Equal(PowerSettings.MonitorBrightness, g);
            Assert.Equal(73, v);
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    [Fact]
    public void PowerSettings_RejectsForeignMessageAndShortData()
    {
        var p = Make(PowerSettings.MonitorBrightness, 2, 73); // длина меньше DWORD
        try
        {
            Assert.False(PowerSettings.TryParse(0x0218, new IntPtr(0x8013), p, out _, out _));
            Assert.False(PowerSettings.TryParse(0x0111, new IntPtr(0x8013), p, out _, out _)); // не WM_POWERBROADCAST
            Assert.False(PowerSettings.TryParse(0x0218, new IntPtr(0x0007), p, out _, out _)); // не PBT_POWERSETTINGCHANGE
            Assert.False(PowerSettings.TryParse(0x0218, new IntPtr(0x8013), IntPtr.Zero, out _, out _));
        }
        finally { Marshal.FreeHGlobal(p); }
    }
}
