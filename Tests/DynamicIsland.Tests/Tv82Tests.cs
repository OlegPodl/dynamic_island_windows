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
