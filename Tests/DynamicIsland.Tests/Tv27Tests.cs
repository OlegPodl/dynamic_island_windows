using System;
using System.Collections.Generic;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv27Tests
{
    private sealed class Fake : IWakeScheduler
    {
        public DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        public readonly List<(DateTime At, Action Cb, bool[] Dead)> Pending = new();
        public int Live => Pending.FindAll(p => !p.Dead[0]).Count;

        public IDisposable Schedule(TimeSpan delay, Action cb)
        {
            var dead = new bool[1];
            Pending.Add((Now + delay, cb, dead));
            return new Disp(dead);
        }

        private sealed class Disp : IDisposable
        {
            private readonly bool[] _d;
            public Disp(bool[] d) { _d = d; }
            public void Dispose() => _d[0] = true;
        }

        public void Advance(TimeSpan t)
        {
            Now += t;
            foreach (var p in Pending.ToArray())
                if (p.At <= Now && !p.Dead[0] && Pending.Remove(p)) p.Cb();
        }
    }

    private static (PomodoroTimer T, Fake F) Make()
    {
        var f = new Fake();
        var t = new PomodoroTimer(f, () => f.Now);
        t.Configure(TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5));
        return (t, f);
    }

    [Fact]
    public void Idle_HasNoTimer()
    {
        var (t, f) = Make();
        Assert.Equal(PomodoroState.Idle, t.State);
        Assert.Equal(0, f.Live);
    }

    [Fact]
    public void Running_HasExactlyOneTimer_AndRemainingCountsDown()
    {
        var (t, f) = Make();
        t.Start();
        Assert.Equal(1, f.Live);
        f.Now += TimeSpan.FromMinutes(10);
        Assert.Equal(TimeSpan.FromMinutes(15), t.Remaining);
    }

    [Fact]
    public void Pause_KillsTimer_AndFreezesRemaining()
    {
        var (t, f) = Make();
        t.Start();
        f.Now += TimeSpan.FromMinutes(10);
        t.Pause();
        Assert.Equal(0, f.Live);
        f.Now += TimeSpan.FromHours(3);
        Assert.Equal(TimeSpan.FromMinutes(15), t.Remaining);
        t.Resume();
        Assert.Equal(1, f.Live);
        f.Advance(TimeSpan.FromMinutes(14));
        Assert.Equal(PomodoroPhase.Work, t.Phase);
        f.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(PomodoroPhase.Break, t.Phase);
    }

    [Fact]
    public void PhaseEnd_FiresCompleted_AndSwitchesWorkBreakWork()
    {
        var (t, f) = Make();
        var done = new List<PomodoroPhase>();
        t.Completed += done.Add;
        t.Start();
        f.Advance(TimeSpan.FromMinutes(25));
        Assert.Equal(PomodoroPhase.Break, t.Phase);
        Assert.Equal(TimeSpan.FromMinutes(5), t.Remaining);
        f.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(PomodoroPhase.Work, t.Phase);
        Assert.Equal(new[] { PomodoroPhase.Work, PomodoroPhase.Break }, done);
        Assert.Equal(1, f.Live);
    }

    [Fact]
    public void Cancel_KillsTimer_AndStaleWakeDoesNothing()
    {
        var (t, f) = Make();
        int completed = 0;
        t.Completed += _ => completed++;
        t.Start();
        var stale = f.Pending[0];
        t.Cancel();
        Assert.Equal(PomodoroState.Idle, t.State);
        Assert.Equal(0, f.Live);
        f.Now += TimeSpan.FromHours(1);
        stale.Cb(); // будильник успел сработать в гонке с Cancel
        Assert.Equal(0, completed);
        Assert.Equal(PomodoroState.Idle, t.State);
    }

    [Fact]
    public void Restart_ReplacesTimer_NoLeak()
    {
        var (t, f) = Make();
        t.Start(); t.Start(); t.Start();
        Assert.Equal(1, f.Live);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(780)]
    public void Configure_RejectsBadLengths(int minutes)
    {
        var (t, _) = Make();
        Assert.Throws<ArgumentOutOfRangeException>(() => t.Configure(TimeSpan.FromMinutes(minutes), TimeSpan.FromMinutes(5)));
        Assert.Throws<ArgumentOutOfRangeException>(() => t.Configure(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(minutes)));
    }

    [Fact]
    public void Changed_FiresOnTransitionsOnly()
    {
        var (t, _) = Make();
        int n = 0;
        t.Changed += () => n++;
        t.Pause(); t.Resume(); t.Cancel();
        Assert.Equal(0, n);
        t.Start(); t.Pause(); t.Resume(); t.Cancel();
        Assert.Equal(4, n);
    }
}
