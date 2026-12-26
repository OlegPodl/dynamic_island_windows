using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// системный монитор. Опрос идёт ТОЛЬКО между Start() и Stop(): пока экран не открыт — ни таймера, ни потока, ни замеров.
/// Лёгкие счётчики — раз в секунду; топ процессов (перебор всех процессов) — не чаще раза в <see cref="TopIntervalMs"/>.
/// Событие Updated приходит из потока пула — подписчик сам переходит в UI-поток.
/// </summary>
internal sealed class SystemMonitorService : IDisposable
{
    public const int TickMs = 1000;
    public const int TopIntervalMs = 2000;
    public const int HistoryPoints = 60;
    public const int TopN = 5;
    private const int DisksEveryTicks = 10;

    private readonly object _gate = new();
    private readonly SystemLoad _load = new();
    private readonly GpuLoad _gpu = new();
    private readonly CpuFrequency _freq = new();
    private readonly History _cpuHistory = new(HistoryPoints);
    private Timer? _timer;
    private long _startTicks;
    private long _lastNetDown, _lastNetUp, _lastNetAt;
    private Dictionary<int, TimeSpan> _prevProc = new();
    private long _lastTopAt;
    private List<AppUsage> _topCpu = new(), _topMem = new();
    private IReadOnlyList<DiskUsage> _disks = Array.Empty<DiskUsage>();
    private int _tick;

    public event Action<SystemSnapshot>? Updated;

    public bool IsRunning { get { lock (_gate) return _timer != null; } }

    private MonitorDetail _detail = MonitorDetail.Full;
    private MonitorPlan _plan = MonitorPlan.For(MonitorDetail.Full);

    public MonitorDetail Detail { get { lock (_gate) return _detail; } }

    /// <summary>Переключить детализацию на лету, без пересоздания: опорные точки сети/топа сбрасываются, диски читаются на ближайшем тике.</summary>
    public void SetDetail(MonitorDetail d)
    {
        lock (_gate)
        {
            if (d == _detail) return;
            _detail = d; _plan = MonitorPlan.For(d);
            _prevProc = new(); _topCpu = new(); _topMem = new();
            _lastTopAt = 0; _lastNetAt = 0; _tick = 0;
            if (!_plan.Disks) _disks = Array.Empty<DiskUsage>();
        }
    }

    public void Start(MonitorDetail detail = MonitorDetail.Full)
    {
        lock (_gate)
        {
            if (_timer != null) return;
            _detail = detail; _plan = MonitorPlan.For(detail); _disks = Array.Empty<DiskUsage>();
            _cpuHistory.Clear();
            _prevProc = new();
            _topCpu = new(); _topMem = new();
            _lastTopAt = 0; _lastNetAt = 0; _tick = 0;
            _load.Sample(); // первый замер CPU — только опорная точка
            if (_gpu.Open()) _gpu.Sample();
            _freq.Open();
            _timer = new Timer(_ => Tick(), null, TickMs, TickMs);
        }
    }

    public void Stop()
    {
        Timer? t;
        lock (_gate) { t = _timer; _timer = null; _prevProc = new(); _topCpu = new(); _topMem = new(); }
        t?.Dispose();
        lock (_gate) { _gpu.Close(); _freq.Close(); }
    }

    public void Dispose() => Stop();

    private void Tick() => Guard(TickCore);

    /// <summary>Колбэк таймера не должен ронять процесс: любое исключение замера глотается, следующий тик пробует снова.</summary>
    internal static bool Guard(Action a)
    {
        try { a(); return true; }
        catch (Exception ex) { try { Log.Write("sysmon: " + ex.GetType().Name); } catch { } return false; }
    }

    private void TickCore()
    {
        SystemSnapshot snap;
        lock (_gate)
        {
            if (_timer == null) return;
            long now = Environment.TickCount64;
            var (cpu, _) = _load.Sample();
            _cpuHistory.Add(cpu);
            double gpu = _gpu.Sample();
            var (used, total) = SystemStats.Ram();
            var (procs, threads) = _plan.Counts ? SystemStats.Counts() : (0, 0);
            var (down, up) = _plan.Net ? NetRates(now) : (0L, 0L);
            if (_plan.Disks && _tick % DisksEveryTicks == 0) _disks = ReadDisks();
            if (_plan.Top && now - _lastTopAt >= TopIntervalMs) RefreshTop(now);
            _tick++;
            snap = new SystemSnapshot(cpu, gpu, _cpuHistory.ToArray(), TimeSpan.FromMilliseconds(now), threads, procs,
                used, total, _disks, down, up, _topCpu, _topMem, _freq.Sample());
        }
        try { Updated?.Invoke(snap); } catch { }
    }

    private (long Down, long Up) NetRates(long now)
    {
        long rx = 0, tx = 0;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var s = ni.GetIPStatistics();
                rx += s.BytesReceived; tx += s.BytesSent;
            }
        }
        catch { }
        long down = 0, up = 0;
        if (_lastNetAt != 0)
        {
            double dt = now - _lastNetAt;
            down = SystemMonitorMath.Rate(_lastNetDown, rx, dt);
            up = SystemMonitorMath.Rate(_lastNetUp, tx, dt);
        }
        _lastNetDown = rx; _lastNetUp = tx; _lastNetAt = now;
        return (down, up);
    }

    private static IReadOnlyList<DiskUsage> ReadDisks()
    {
        var list = new List<DiskUsage>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                list.Add(new DiskUsage(d.Name.TrimEnd('\\'), d.AvailableFreeSpace, d.TotalSize));
            }
        }
        catch { }
        return list;
    }

    private void RefreshTop(long now)
    {
        double elapsed = _lastTopAt == 0 ? 0 : now - _lastTopAt;
        var cur = new List<ProcSample>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                cur.Add(new ProcSample(p.Id, p.ProcessName, SafeCpu(p), p.WorkingSet64));
            }
            catch { }
            finally { p.Dispose(); }
        }
        var (c, m) = SystemMonitorMath.Top(_prevProc, cur, elapsed, Environment.ProcessorCount, TopN);
        _topCpu = c; _topMem = m;
        _prevProc = cur.ToDictionary(x => x.Pid, x => x.Cpu);
        _lastTopAt = now;
    }

    private static TimeSpan SafeCpu(Process p)
    {
        try { return p.TotalProcessorTime; } catch { return TimeSpan.Zero; } // чужие/системные процессы без доступа
    }
}
