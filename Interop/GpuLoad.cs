using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>
/// TV-54: загрузка GPU через D3DKMTQueryStatistics (то же, что читает диспетчер задач): накопленное RunningTime каждого движка (node)
/// каждого адаптера; процент — max по движкам за интервал. Это в разы дешевле счётчиков PDH «GPU Engine»
/// (замер: 454 экземпляра, ~90 мс CPU и +8 МБ на один опрос) — здесь ~50 системных вызовов без аллокаций.
/// Раскладка структур проверена пробой на Windows 11: результат начинается со смещения 24, запрос узла — со смещения 800.
/// Не потокобезопасен; адаптеры открываются в Open() и закрываются в Close() — между ними держится только сэмпл-буфер.
/// </summary>
internal sealed class GpuLoad : IDisposable
{
    private const int Buf = 2048;
    private const int TypeAdapter = 0, TypeNode = 5;
    private const int ResultOff = 24;      // QueryResult после Type(4)+LUID(8)+pad+hProcess(8)
    private const int NodeQueryOff = 800;  // D3DKMT_QUERYSTATISTICS_QUERY_ELEMENT после QueryResult

    private readonly List<(uint Lo, int Hi, int Nodes)> _adapters = new();
    private IntPtr _buf = IntPtr.Zero;
    private long[]? _prev;
    private long _prevAt;
    private double _last;

    /// <summary>Перечислить адаптеры. false — GPU-статистики нет (старая ОС, виртуалка).</summary>
    public bool Open()
    {
        Close();
        try
        {
            var e = new EnumAdapters2();
            if (D3DKMTEnumAdapters2(ref e) != 0 || e.Count == 0) return false;
            int sz = Marshal.SizeOf<AdapterInfo>();
            e.Adapters = Marshal.AllocHGlobal(sz * (int)e.Count);
            try
            {
                if (D3DKMTEnumAdapters2(ref e) != 0) return false;
                _buf = Marshal.AllocHGlobal(Buf);
                for (int i = 0; i < e.Count; i++)
                {
                    var ai = Marshal.PtrToStructure<AdapterInfo>(e.Adapters + i * sz);
                    var close = new CloseAdapter { Handle = ai.Handle };
                    D3DKMTCloseAdapter(ref close); // handle нужен только для закрытия; статистика ходит по LUID
                    Prepare(TypeAdapter, ai.Lo, ai.Hi);
                    if (D3DKMTQueryStatistics(_buf) != 0) continue;
                    int nodes = Marshal.ReadInt32(_buf, ResultOff + 4); // ADAPTER_INFORMATION: NbSegments, NodeCount
                    if (nodes > 0 && nodes <= 64) _adapters.Add((ai.Lo, ai.Hi, nodes));
                }
            }
            finally { Marshal.FreeHGlobal(e.Adapters); }
            return _adapters.Count > 0;
        }
        catch { Close(); return false; }
    }

    /// <summary>Загрузка GPU 0..100 с прошлого вызова. Первый вызов — опорная точка, возвращает 0.</summary>
    public double Sample()
    {
        if (_buf == IntPtr.Zero || _adapters.Count == 0) return 0;
        var cur = new List<long>();
        foreach (var (lo, hi, nodes) in _adapters)
            for (int n = 0; n < nodes; n++)
            {
                Prepare(TypeNode, lo, hi);
                Marshal.WriteInt32(_buf, NodeQueryOff, n);
                cur.Add(D3DKMTQueryStatistics(_buf) == 0 ? Marshal.ReadInt64(_buf, ResultOff) : 0);
            }
        long now = Environment.TickCount64;
        var arr = cur.ToArray();
        if (_prev != null && _prev.Length == arr.Length)
            _last = SystemMonitorMath.GpuPercent(_prev, arr, (now - _prevAt) * 10_000.0);
        _prev = arr; _prevAt = now;
        return _last;
    }

    private void Prepare(int type, uint lo, int hi)
    {
        for (int i = 0; i < Buf; i += 8) Marshal.WriteInt64(_buf, i, 0);
        Marshal.WriteInt32(_buf, 0, type);
        Marshal.WriteInt32(_buf, 4, (int)lo);
        Marshal.WriteInt32(_buf, 8, hi);
    }

    public void Close()
    {
        if (_buf != IntPtr.Zero) { Marshal.FreeHGlobal(_buf); _buf = IntPtr.Zero; }
        _adapters.Clear(); _prev = null; _prevAt = 0; _last = 0;
    }

    public void Dispose() => Close();

    [StructLayout(LayoutKind.Sequential)] private struct AdapterInfo { public uint Handle; public uint Lo; public int Hi; public uint Sources; public int Pm; }
    [StructLayout(LayoutKind.Sequential)] private struct EnumAdapters2 { public uint Count; public IntPtr Adapters; }
    [StructLayout(LayoutKind.Sequential)] private struct CloseAdapter { public uint Handle; }

    [DllImport("gdi32.dll")] private static extern int D3DKMTEnumAdapters2(ref EnumAdapters2 e);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(ref CloseAdapter c);
    [DllImport("gdi32.dll")] private static extern int D3DKMTQueryStatistics(IntPtr q);
}
