using System;
using System.Collections.Generic;
using System.Windows.Interop;
using System.Windows.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// История буфера обмена: последние N текстов, только в памяти. Слушает WM_CLIPBOARDUPDATE, пока включена;
/// выключена — слушатель снят, ничего не читается. Содержимое не пишется ни на диск, ни в журнал.
/// Копии с пометкой «не запоминать» (менеджеры паролей) пропускаются. Создавать и звать в UI-потоке.
/// </summary>
public sealed class ClipboardHistoryService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly ClipboardHistory _history;
    private HwndSource? _source;
    private IntPtr _hwnd;
    private bool _listening, _readQueued, _disposed;

    public ClipboardHistoryService(Dispatcher dispatcher, int size = ClipboardHistory.DefaultSize)
    {
        _dispatcher = dispatcher;
        _history = new ClipboardHistory(size);
    }

    /// <summary>Новые сверху. Только для чтения.</summary>
    public IReadOnlyList<ClipEntry> Items => _history.Items;

    /// <summary>Список изменился. UI-поток.</summary>
    public event Action? Changed;

    public bool Enabled => _listening;

    /// <summary>Включить/выключить запись. Выключение очищает историю: хранить то, что мы больше не ведём, незачем.</summary>
    public void SetEnabled(bool on)
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;
        if (on && !_listening)
        {
            _listening = ClipboardNative.AddListener(_hwnd);
            if (!_listening) Log.Write("clipboard listener not registered");
            else if (BenchMode.DemoOn) SeedDemo();
        }
        else if (!on && _listening)
        {
            ClipboardNative.RemoveListener(_hwnd);
            _listening = false;
            Clear();
        }
    }

    /// <summary>TV-179: демо-стенд (BENCH+DEMO) показывает выдуманную историю; настоящий буфер обмена не читается и не пишется.</summary>
    private void SeedDemo()
    {
        var now = DateTimeOffset.Now;
        bool any = false;
        foreach (var t in new[] { "Lorem ipsum dolor sit amet", "https://example.com/demo", "Встреча в 15:00, переговорная 2" })
        { any |= _history.Add(t, now); now = now.AddSeconds(1); }
        if (any) Changed?.Invoke();
    }

    public void Resize(int size)
    {
        _history.Resize(size);
        Changed?.Invoke();
    }

    /// <summary>Привязаться к окну пилюли. enabled — запись включена в настройках.</summary>
    public void Start(IntPtr hwnd, bool enabled)
    {
        _hwnd = hwnd;
        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);
        SetEnabled(enabled);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == ClipboardNative.WM_CLIPBOARDUPDATE && _listening && !_readQueued)
        {
            // Одна копия шлёт несколько сообщений подряд: читаем один раз, не в самом обработчике сообщения
            _readQueued = true;
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ReadNow));
        }
        return IntPtr.Zero;
    }

    private void ReadNow()
    {
        _readQueued = false;
        if (_disposed || !_listening || BenchMode.DemoOn) return; // TV-179: демо-стенд системный буфер не читает
        try
        {
            if (ClipboardNative.ReadText(_hwnd, out var text) == ClipboardNative.ReadStatus.Text
                && _history.Add(text, DateTimeOffset.Now))
                Changed?.Invoke();
        }
        catch (Exception ex) { Log.Write($"clipboard read failed: {ex.GetType().Name}"); } // без текста: он может быть секретом
    }

    /// <summary>Положить запись обратно в буфер обмена. ТОЛЬКО по явному действию пользователя в пилюле
    /// (клик по записи); не звать из LocalApi, уведомлений и хуков. Дальше пользователь вставляет сам (Ctrl+V).</summary>
    public bool Copy(long id)
    {
        var e = _history.Find(id);
        return e != null && ClipboardNative.WriteText(_hwnd, e.Text);
    }

    public void Remove(long id)
    {
        if (_history.Remove(id)) Changed?.Invoke();
    }

    public void Clear()
    {
        if (_history.Items.Count == 0) return;
        _history.Clear();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_listening && _hwnd != IntPtr.Zero) ClipboardNative.RemoveListener(_hwnd);
        _listening = false;
        _source?.RemoveHook(WndProc);
        _history.Clear();
    }
}
