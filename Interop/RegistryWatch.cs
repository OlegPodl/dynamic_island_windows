using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace DynamicIsland.Interop;

/// <summary>
/// Подписка на изменения ветки реестра (RegNotifyChangeKeyValue, асинхронно, с поддеревом) — без опроса и без своего потока:
/// ожидание висит на пуле потоков (RegisterWaitForSingleObject). Колбэк вызывается в пуле после каждой пачки изменений.
/// </summary>
internal sealed class RegistryWatch : IDisposable
{
    private const int REG_NOTIFY_CHANGE_NAME = 0x1;
    private const int REG_NOTIFY_CHANGE_LAST_SET = 0x4;
    private const int REG_NOTIFY_THREAD_AGNOSTIC = 0x10000000; // ожидание не снимается, когда поток пула уходит

    [DllImport("advapi32.dll")]
    private static extern int RegNotifyChangeKeyValue(SafeRegistryHandle hKey, bool bWatchSubtree, int dwNotifyFilter,
        SafeWaitHandle hEvent, bool fAsynchronous);

    private readonly RegistryKey _key;
    private readonly AutoResetEvent _signal = new(false);
    private readonly Action _changed;
    private readonly object _gate = new();
    private RegisteredWaitHandle? _wait;
    private bool _disposed;

    private RegistryWatch(RegistryKey key, Action changed) { _key = key; _changed = changed; }

    /// <summary>Начать слушать HKCU\subKey. Ветки нет или подписка не удалась — null.</summary>
    public static RegistryWatch? Start(string subKey, Action changed)
    {
        var key = Registry.CurrentUser.OpenSubKey(subKey, false);
        if (key == null) return null;
        var w = new RegistryWatch(key, changed);
        if (!w.Arm()) { w.Dispose(); return null; }
        w._wait = ThreadPool.RegisterWaitForSingleObject(w._signal, (_, _) => w.OnSignal(), null, Timeout.Infinite, false);
        return w;
    }

    /// <summary>Открытый ключ для чтения снимка (только читать; не закрывать).</summary>
    public RegistryKey Key => _key;

    private bool Arm()
    {
        int rc = RegNotifyChangeKeyValue(_key.Handle, true,
            REG_NOTIFY_CHANGE_NAME | REG_NOTIFY_CHANGE_LAST_SET | REG_NOTIFY_THREAD_AGNOSTIC, _signal.SafeWaitHandle, true);
        return rc == 0;
    }

    private void OnSignal()
    {
        lock (_gate)
        {
            if (_disposed) return;
            // Сначала перевзвести, потом читать: изменение между чтением и перевзводом не потеряется
            if (!Arm()) DynamicIsland.Core.Log.Write("registry watch: re-arm failed");
        }
        _changed();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _wait?.Unregister(null);
        _key.Dispose(); // закрытие ключа снимает и саму подписку
        _signal.Dispose();
    }
}
