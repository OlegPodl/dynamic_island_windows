using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

/// <summary>Сброс рабочего набора своего процесса: страницы уходят из «занятой» RAM и при нужде подкачиваются обратно.</summary>
internal static class WorkingSet
{
    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(IntPtr process);

    public static void Trim()
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            var before = me.WorkingSet64;
            var ok = EmptyWorkingSet(me.Handle);
            me.Refresh();
            Core.Log.Write($"working set trim: ok={ok} {before >> 20} -> {me.WorkingSet64 >> 20} MB");
        }
        catch (Exception ex) { Core.Log.Write("working set trim failed: " + ex.Message); }
    }
}
