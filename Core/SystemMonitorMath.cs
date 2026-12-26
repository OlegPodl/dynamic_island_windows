using System;
using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Один процесс в замере: накопленное CPU-время и память.</summary>
internal readonly record struct ProcSample(int Pid, string Name, TimeSpan Cpu, long MemBytes);

/// <summary>Строка топа: приложение (все процессы с одним именем сложены вместе).</summary>
internal readonly record struct AppUsage(string Name, double CpuPercent, long MemBytes, int Processes);

/// <summary>Диск: свободно/всего байт.</summary>
internal readonly record struct DiskUsage(string Name, long FreeBytes, long TotalBytes);

/// <summary>Снимок для экрана «системный монитор». CpuHistory — от старых к новым, проценты 0..100.</summary>
internal sealed record SystemSnapshot(
    double Cpu, double Gpu, IReadOnlyList<double> CpuHistory, TimeSpan Uptime, int Threads, int Processes,
    long RamUsedBytes, long RamTotalBytes, IReadOnlyList<DiskUsage> Disks,
    long NetDownBytesPerSec, long NetUpBytesPerSec,
    IReadOnlyList<AppUsage> TopCpu, IReadOnlyList<AppUsage> TopMem, int CpuMhz = 0)
{
    /// <summary>Занятая память в процентах 0..100.</summary>
    public double RamPercent => SystemMonitorMath.Percent(RamUsedBytes, RamTotalBytes);
}

/// <summary>Чистая математика монитора: без обращений к системе, тестируется на числах.</summary>
internal static class SystemMonitorMath
{
    /// <summary>Текущая частота, МГц = базовая × «% Processor Performance» / 100 (на турбо процент выше 100). Мусор → 0; потолок ×6 от базовой.</summary>
    public static int CpuMhz(int baseMhz, double perfPercent)
    {
        if (baseMhz <= 0 || double.IsNaN(perfPercent) || perfPercent <= 0) return 0;
        return (int)Math.Round(baseMhz * Math.Min(perfPercent, 600) / 100.0);
    }

    public static double Percent(long part, long total) => total <= 0 ? 0 : Math.Clamp(100.0 * part / total, 0, 100);

    /// <summary>
    /// Загрузка GPU: максимум по движкам (как в диспетчере задач) из приращения RunningTime (единицы 100 нс) за интервал.
    /// Сбросившийся счётчик (cur &lt; prev) даёт 0 для этого движка; результат зажат в 0..100.
    /// </summary>
    public static double GpuPercent(IReadOnlyList<long> prev, IReadOnlyList<long> cur, double elapsed100ns)
    {
        if (elapsed100ns <= 0 || prev.Count != cur.Count) return 0;
        double best = 0;
        for (int i = 0; i < cur.Count; i++)
        {
            best = Math.Max(best, (cur[i] - prev[i]) / elapsed100ns * 100.0);
        }
        return Math.Clamp(best, 0, 100);
    }

    /// <summary>Скорость в байтах/с по разнице счётчиков; сброс счётчика (cur &lt; prev) или нулевое время — 0.</summary>
    public static long Rate(long prev, long cur, double elapsedMs) =>
        elapsedMs <= 0 || cur < prev ? 0 : (long)((cur - prev) * 1000.0 / elapsedMs);

    /// <summary>
    /// Топ приложений за интервал. CPU% — доля всех ядер (как «ЦП» диспетчера: 100% = все ядра заняты).
    /// Процесс без предыдущего замера (новый) в CPU-топ не попадает с нулём, а не со всей своей историей.
    /// </summary>
    public static (List<AppUsage> TopCpu, List<AppUsage> TopMem) Top(
        IReadOnlyDictionary<int, TimeSpan> prevCpu, IReadOnlyList<ProcSample> cur, double elapsedMs, int cores, int n)
    {
        cores = Math.Max(1, cores);
        var byName = new Dictionary<string, (double cpu, long mem, int cnt)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in cur)
        {
            double cpu = 0;
            if (elapsedMs > 0 && prevCpu.TryGetValue(p.Pid, out var before) && p.Cpu >= before)
                cpu = (p.Cpu - before).TotalMilliseconds / (elapsedMs * cores) * 100.0;
            byName.TryGetValue(p.Name, out var acc);
            byName[p.Name] = (acc.cpu + cpu, acc.mem + p.MemBytes, acc.cnt + 1);
        }
        var all = byName.Select(kv => new AppUsage(kv.Key, Math.Clamp(kv.Value.cpu, 0, 100), kv.Value.mem, kv.Value.cnt)).ToList();
        n = Math.Max(0, n);
        return (all.Where(a => a.CpuPercent > 0).OrderByDescending(a => a.CpuPercent).ThenBy(a => a.Name).Take(n).ToList(),
                all.OrderByDescending(a => a.MemBytes).ThenBy(a => a.Name).Take(n).ToList());
    }
}

/// <summary>Кольцевая история для графика: хранит последние <c>capacity</c> значений.</summary>
internal sealed class History
{
    private readonly double[] _buf;
    private int _count, _head;

    public History(int capacity) => _buf = new double[Math.Max(1, capacity)];

    public void Add(double v)
    {
        _buf[_head] = v;
        _head = (_head + 1) % _buf.Length;
        if (_count < _buf.Length) _count++;
    }

    /// <summary>От старых к новым.</summary>
    public double[] ToArray()
    {
        var r = new double[_count];
        int start = (_head - _count + _buf.Length) % _buf.Length;
        for (int i = 0; i < _count; i++) r[i] = _buf[(start + i) % _buf.Length];
        return r;
    }

    public void Clear() { _count = 0; _head = 0; }
}

/// <summary>Детализация монитора: Light — только CPU/RAM/GPU (хаб), Full — ещё потоки, диски, сеть и топ приложений.</summary>
internal enum MonitorDetail { Light, Full }

/// <summary>Что считать на тике при выбранной детализации (то, что не нужно, не опрашивается вовсе).</summary>
internal readonly record struct MonitorPlan(bool Counts, bool Disks, bool Net, bool Top)
{
    public static MonitorPlan For(MonitorDetail d) =>
        d == MonitorDetail.Full ? new MonitorPlan(true, true, true, true) : new MonitorPlan(false, false, false, false);
}
