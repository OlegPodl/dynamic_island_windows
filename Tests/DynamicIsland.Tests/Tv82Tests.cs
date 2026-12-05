using System;
using System.Collections.Generic;
using System.Linq;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-82: каждый HUD раскладки оставляет в журнале одну строку — по ней разбираем ложные срабатывания.</summary>
public class Tv82Tests
{
    private const long Ru = 0x04190419, En = 0x04090409;

    private static string[] Lines(string marker) =>
        TestLog.ReadAll().Split('\n').Where(l => l.Contains(marker)).Select(l => l.TrimEnd('\r')).ToArray();

    [Fact]
    public void LogLine_Format() =>
        Assert.Equal("layout: hud 0419 -> 0409 cls=Notepad proc=notepad focus=Edit",
            KeyboardLayouts.LogLine(0x0419, 0x0409, "Notepad", new LayoutOrigin("notepad", "Edit")));

    [Fact]
    public void LogLine_Unknown_AndNoFocus() =>
        Assert.Equal("layout: hud 0409 -> 0419 cls=? proc=? focus=none", KeyboardLayouts.LogLine(0x0409, 0x0419, null, default));

    [Fact]
    public void LogLine_ForeignNames_OneLine_Bounded()
    {
        var line = KeyboardLayouts.LogLine(0x0409, 0x0419, "a\r\nb\u2028c", new LayoutOrigin(new string('p', 500), "f\0"));
        Assert.Contains("cls=a??b?c ", line);
        Assert.Contains("proc=" + new string('p', 80) + " ", line);
        Assert.EndsWith("focus=f?", line);
    }

    [Fact]
    public void Service_OneLinePerHud_NoneOnPolls()
    {
        var cls = "Tv82Win" + Guid.NewGuid().ToString("N");
        var now = new LayoutSample(Ru, cls, 7);
        int asked = 0;
        var got = new List<LayoutChange>();
        using var s = new KeyboardLayoutService(a => a(), () => now, osHooks: false)
        {
            Origin = x => { asked++; return new LayoutOrigin("proc" + x.ProcessId, "Focus"); },
        };
        s.Changed += got.Add;
        s.SetEnabled(true); s.Sample(); s.Sample();
        Assert.Empty(Lines(cls));          // отсчёт и опросы без смены — тишина
        Assert.Equal(0, asked);            // и процесс не спрашиваем

        now = new LayoutSample(En, cls, 7); s.Sample(); s.Sample();
        Assert.Single(got);
        Assert.Equal(1, asked);
        Assert.EndsWith($"layout: hud 0419 -> 0409 cls={cls} proc=proc7 focus=Focus", Assert.Single(Lines(cls)));
    }

    [Fact]
    public void Service_OriginFails_HudAndLineStay()
    {
        var cls = "Tv82Win" + Guid.NewGuid().ToString("N");
        var now = new LayoutSample(Ru, cls);
        var got = new List<LayoutChange>();
        using var s = new KeyboardLayoutService(a => a(), () => now, osHooks: false) { Origin = _ => throw new InvalidCastException() };
        s.Changed += got.Add;
        s.SetEnabled(true);
        now = new LayoutSample(En, cls); s.Sample();
        Assert.Single(got);
        Assert.EndsWith($"cls={cls} proc=? focus=none", Assert.Single(Lines(cls)));
    }

    [Fact]
    public void Real_Origin_OwnProcess()
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var o = FocusLayout.Origin(new LayoutSample(Ru, "x", (uint)me.Id));
        Assert.Equal(me.ProcessName, o.Process);
        Assert.Null(o.FocusClass);
    }
}

/// <summary>TV-82: в режиме одного языка смена окна сама язык не меняет — владелец видел ложный HUD на Telegram → Firefox при RU в обоих.</summary>
public class Tv82SettleTests
{
    private const long Ru = 0x04190419, En = 0x04090409;
    private static readonly long Settle = (long)LayoutTracker.SettleAfterSwitch.TotalMilliseconds;

    private static LayoutSample At(long hkl, int window, int focus = 0, string cls = "App", bool perWindow = false) =>
        new(hkl, cls, 0, focus, window, perWindow);

    private static LayoutTracker Baseline(bool perWindow = false)
    {
        var t = new LayoutTracker();
        Assert.False(t.OnSample(At(Ru, 1, perWindow: perWindow), 1000, out _));
        return t;
    }

    [Fact]
    public void StaleLayoutAfterSwitch_ThenSynced_NoHud()
    {
        var t = Baseline();
        Assert.False(t.OnSample(At(En, 2), 5000, out _));                // миг активации: старая раскладка
        Assert.False(t.OnSample(At(En, 2), 5000 + Settle - 1, out _));
        Assert.False(t.OnSample(At(Ru, 2), 5000 + Settle, out _));
        Assert.False(t.OnSample(At(Ru, 2), 9000, out _));
    }

    [Fact]
    public void ChangeWithSwitch_NeverShown_BecomesBaseline()
    {
        var t = Baseline();
        Assert.False(t.OnSample(At(En, 2), 5000, out _));
        Assert.False(t.OnSample(At(En, 2), 5000 + Settle, out _));       // перебазировали молча
        Assert.False(t.OnSample(At(En, 2), 9000, out _));
        Assert.True(t.OnSample(At(Ru, 2), 9250, out var c));             // дальше — настоящая смена в окне
        Assert.Equal("RU", c.Short);
    }

    [Fact]
    public void SameWindow_SwitchShownAtOnce()
    {
        var t = Baseline();
        Assert.True(t.OnSample(At(En, 1), 1010, out _));                 // первое окно — отсчёт, не переход
        Assert.False(t.OnSample(At(En, 2), 5000, out _));
        Assert.False(t.OnSample(At(En, 2), 5000 + Settle, out _));
        Assert.True(t.OnSample(At(Ru, 2), 5001 + Settle, out _));
    }

    [Fact]
    public void FocusMovedInsideWindow_AlsoSwitch()
    {
        var t = Baseline();
        Assert.False(t.OnSample(At(En, 1, focus: 7), 5000, out _));
        Assert.False(t.OnSample(At(Ru, 1), 5100, out _));
    }

    [Fact]
    public void BackToSameWindowThroughShell_ShownAtOnce()
    {
        var t = Baseline();
        Assert.False(t.OnSample(At(Ru, 3, cls: "XamlExplorerHostIslandWindow"), 4000, out _));
        Assert.True(t.OnSample(At(En, 1), 5000, out _));                 // то же окно — не переход
    }

    [Fact]
    public void PerWindowInput_OwnerRule_ShownAtOnce()
    {
        var t = Baseline(perWindow: true);
        Assert.True(t.OnSample(At(En, 2, perWindow: true), 5000, out var c)); // tg 412: окно с другой раскладкой
        Assert.Equal("EN", c.Short);
    }

    [Fact]
    public void Service_UsesClock()
    {
        long now = 1000;
        var s1 = At(Ru, 1);
        var got = new List<LayoutChange>();
        using var s = new KeyboardLayoutService(a => a(), () => s1, osHooks: false) { Clock = () => now, Origin = _ => default };
        s.Changed += got.Add;
        s.SetEnabled(true);
        s1 = At(Ru, 2); now = 5000; s.Sample();
        now = 5000 + Settle; s.Sample();
        s1 = At(En, 2); now += 1; s.Sample();
        Assert.Single(got);
    }

    [Fact]
    public void Real_Current_CarriesWindow()
    {
        var s = FocusLayout.Current();
        if (s.Hkl != 0) Assert.NotEqual(IntPtr.Zero, s.Window); // без окна переднего плана судить нечем
    }

    [Fact]
    public void Real_Origin_WindowNoLongerOfThatProcess_NoName()
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var o = FocusLayout.Origin(new LayoutSample(Ru, "x", (uint)me.Id, Window: -12345)); // окна нет — pid не подтверждён
        Assert.Null(o.Process);
    }
}

/// <summary>TV-82: режим ввода читаем только при смене окна или фокуса (замечание pentester, минимум CPU).</summary>
public class Tv82InputModeTests
{
    [Fact]
    public void AskedOnlyWhenWindowOrFocusChanges()
    {
        int asked = 0;
        bool mode = false;
        var c = new InputModeCache(() => { asked++; return mode; });
        Assert.False(c.Get(1, 2));
        mode = true;
        Assert.False(c.Get(1, 2));
        Assert.Equal(1, asked);
        Assert.True(c.Get(1, 3));
        mode = false;
        Assert.False(c.Get(4, 3));
        Assert.False(c.Get(4, 3));
        Assert.Equal(3, asked);
    }

    [Fact]
    public void FirstCall_NoWindow_StillAsks() => Assert.True(new InputModeCache(() => true).Get(IntPtr.Zero, IntPtr.Zero));
}
