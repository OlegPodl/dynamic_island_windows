using System;
using System.Collections.Generic;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv54Tests
{
    [Fact]
    public void Rate_BytesPerSecond() => Assert.Equal(2000, SystemMonitorMath.Rate(1000, 5000, 2000));

    [Fact]
    public void Rate_CounterResetOrNoTime_IsZero()
    {
        Assert.Equal(0, SystemMonitorMath.Rate(5000, 100, 1000));
        Assert.Equal(0, SystemMonitorMath.Rate(0, 100, 0));
    }

    [Fact]
    public void History_KeepsLastN_OldestFirst()
    {
        var h = new History(3);
        for (int i = 1; i <= 5; i++) h.Add(i);
        Assert.Equal(new double[] { 3, 4, 5 }, h.ToArray());
    }

    [Fact]
    public void History_PartialAndClear()
    {
        var h = new History(5);
        h.Add(1); h.Add(2);
        Assert.Equal(new double[] { 1, 2 }, h.ToArray());
        h.Clear();
        Assert.Empty(h.ToArray());
    }

    [Fact]
    public void Top_CpuPercentIsShareOfAllCores_GroupedByName()
    {
        // 2 ядра, интервал 1000 мс: два процесса chrome по 500 мс CPU = 1000 мс из 2000 = 50%
        var prev = new Dictionary<int, TimeSpan> { [1] = TimeSpan.Zero, [2] = TimeSpan.Zero, [3] = TimeSpan.Zero };
        var cur = new List<ProcSample>
        {
            new(1, "chrome", TimeSpan.FromMilliseconds(500), 100),
            new(2, "chrome", TimeSpan.FromMilliseconds(500), 200),
            new(3, "code", TimeSpan.FromMilliseconds(100), 900),
        };
        var (cpu, mem) = SystemMonitorMath.Top(prev, cur, 1000, 2, 5);
        Assert.Equal("chrome", cpu[0].Name);
        Assert.Equal(50, cpu[0].CpuPercent, 3);
        Assert.Equal(2, cpu[0].Processes);
        Assert.Equal(300, cpu[0].MemBytes);
        Assert.Equal("code", mem[0].Name); // 900 > 300 по памяти
    }

    [Fact]
    public void Top_NewProcessWithoutPrevious_IsNotCountedWithItsWholeHistory()
    {
        var cur = new List<ProcSample> { new(9, "new", TimeSpan.FromMinutes(30), 10) };
        var (cpu, _) = SystemMonitorMath.Top(new Dictionary<int, TimeSpan>(), cur, 1000, 4, 5);
        Assert.Empty(cpu);
    }

    [Fact]
    public void Top_LimitsToN_AndClampsPercent()
    {
        var prev = new Dictionary<int, TimeSpan>();
        var cur = new List<ProcSample>();
        for (int i = 0; i < 10; i++) { prev[i] = TimeSpan.Zero; cur.Add(new ProcSample(i, "p" + i, TimeSpan.FromMilliseconds(100 * (i + 1)), i)); }
        var (cpu, mem) = SystemMonitorMath.Top(prev, cur, 1000, 1, 3);
        Assert.Equal(3, cpu.Count);
        Assert.Equal(3, mem.Count);
        Assert.All(cpu, a => Assert.InRange(a.CpuPercent, 0, 100));
        Assert.Equal("p9", cpu[0].Name);
    }

    [Fact]
    public void Service_NotRunningUntilStart_StopsCleanly()
    {
        using var s = new SystemMonitorService();
        Assert.False(s.IsRunning);
        s.Start();
        Assert.True(s.IsRunning);
        s.Start(); // повторный Start — не второй таймер
        s.Stop();
        Assert.False(s.IsRunning);
        s.Stop();
    }

    [Fact]
    public void Service_DeliversSnapshotWhileRunning_AndNothingAfterStop()
    {
        using var s = new SystemMonitorService();
        SystemSnapshot? got = null;
        using var ev = new System.Threading.ManualResetEventSlim();
        s.Updated += x => { got = x; ev.Set(); };
        s.Start();
        Assert.True(ev.Wait(4000));
        s.Stop();
        Assert.NotNull(got);
        Assert.True(got!.RamTotalBytes > 0);
        Assert.True(got.Threads > 0);
        Assert.True(got.Uptime > TimeSpan.Zero);
        int after = 0;
        s.Updated += _ => after++;
        System.Threading.Thread.Sleep(1500);
        Assert.Equal(0, after);
    }

    [Fact]
    public void Gpu_IsMaxOverEngines_In100nsUnits()
    {
        // интервал 1 с = 10 000 000 единиц; движок 0 занят 2 500 000 (25%), движок 1 — 6 000 000 (60%)
        var r = SystemMonitorMath.GpuPercent(new long[] { 100, 100 }, new long[] { 2_500_100, 6_000_100 }, 10_000_000);
        Assert.Equal(60, r, 3);
    }

    [Fact]
    public void Gpu_CounterResetNoTimeOrLengthChange_IsZeroAndClamped()
    {
        Assert.Equal(0, SystemMonitorMath.GpuPercent(new long[] { 500 }, new long[] { 100 }, 1000));
        Assert.Equal(0, SystemMonitorMath.GpuPercent(new long[] { 0 }, new long[] { 100 }, 0));
        Assert.Equal(0, SystemMonitorMath.GpuPercent(new long[] { 0 }, new long[] { 1, 2 }, 1000));
        Assert.Equal(100, SystemMonitorMath.GpuPercent(new long[] { 0 }, new long[] { 5000 }, 1000));
    }

    [Fact]
    public void Percent_RamShare()
    {
        Assert.Equal(25, SystemMonitorMath.Percent(4, 16), 3);
        Assert.Equal(0, SystemMonitorMath.Percent(4, 0));
        Assert.Equal(100, SystemMonitorMath.Percent(40, 16));
    }

    [Fact]
    public void Gpu_LiveSample_IsWithinRange()
    {
        using var g = new DynamicIsland.Interop.GpuLoad();
        if (!g.Open()) return; // нет GPU-статистики (виртуалка) — нечего проверять
        g.Sample();
        System.Threading.Thread.Sleep(300);
        Assert.InRange(g.Sample(), 0, 100);
    }

    [Fact]
    public void Guard_SwallowsExceptions_AndReportsIt()
    {
        Assert.False(SystemMonitorService.Guard(() => throw new InvalidOperationException()));
        Assert.True(SystemMonitorService.Guard(() => { }));
    }

    [Fact]
    public void Plan_LightDoesNoExpensiveWork_FullDoesAll()
    {
        var l = MonitorPlan.For(MonitorDetail.Light);
        Assert.False(l.Top); Assert.False(l.Disks); Assert.False(l.Net); Assert.False(l.Counts);
        var f = MonitorPlan.For(MonitorDetail.Full);
        Assert.True(f.Top); Assert.True(f.Disks); Assert.True(f.Net); Assert.True(f.Counts);
    }

    private static SystemSnapshot NextSnapshot(SystemMonitorService s, System.Func<SystemSnapshot, bool> accept)
    {
        SystemSnapshot? got = null;
        using var ev = new System.Threading.ManualResetEventSlim();
        void H(SystemSnapshot x) { if (accept(x)) { got = x; ev.Set(); } }
        s.Updated += H;
        Assert.True(ev.Wait(8000));
        s.Updated -= H;
        return got!;
    }

    [Fact]
    public void Light_SnapshotHasLoadOnly_AndSwitchesToFullWithoutRestart()
    {
        using var s = new SystemMonitorService();
        s.Start(MonitorDetail.Light);
        var l = NextSnapshot(s, _ => true);
        Assert.True(l.RamTotalBytes > 0);
        Assert.Empty(l.TopMem); Assert.Empty(l.TopCpu); Assert.Empty(l.Disks);
        Assert.Equal(0, l.Threads); Assert.Equal(0, l.NetDownBytesPerSec);
        s.SetDetail(MonitorDetail.Full);
        Assert.Equal(MonitorDetail.Full, s.Detail);
        var f = NextSnapshot(s, x => x.TopMem.Count > 0);
        Assert.True(f.Threads > 0);
        Assert.NotEmpty(f.Disks);
        s.SetDetail(MonitorDetail.Light);
        var l2 = NextSnapshot(s, x => x.TopMem.Count == 0);
        Assert.Empty(l2.Disks);
        Assert.True(s.IsRunning);
    }
}
