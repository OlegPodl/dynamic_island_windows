using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>
/// «Загрузка завершена» (TV-49): FileSystemWatcher на папке «Загрузки». Содержимое файлов не читаем (только имя и размер).
/// Ни постоянного таймера, ни опроса: одноразовая проверка размера заводится только на новый файл с итоговым именем.
/// Выключено — наблюдателя нет. Создавать и Dispose в UI-потоке.
/// </summary>
public sealed class DownloadAlertsService : IDisposable
{
    private static readonly Guid FolderDownloads = new("374DE290-123F-4565-9164-39C4925E467B");

    private readonly IslandQueue _queue;
    private readonly Dispatcher _dispatcher;
    private readonly DownloadGate _gate = new();
    private FileSystemWatcher? _watcher;
    private volatile bool _on, _disposed;

    public DownloadAlertsService(IslandQueue queue, Dispatcher dispatcher)
    {
        _queue = queue; _dispatcher = dispatcher;
    }

    /// <summary>Включить/выключить из настроек (ShowDownloadAlerts).</summary>
    public void SetEnabled(bool enabled)
    {
        if (_disposed || enabled == _on) return;
        _on = enabled;
        if (enabled) StartWatching(); else StopWatching();
    }

    private void StartWatching()
    {
        try
        {
            var dir = DownloadsFolder();
            if (dir == null || !Directory.Exists(dir)) { _on = false; return; }
            _watcher = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName, IncludeSubdirectories = false };
            _watcher.Created += OnCreated;
            _watcher.Renamed += OnRenamed;
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { _on = false; Log.Write($"downloads watcher failed: {ex.Message}"); }
    }

    private void StopWatching()
    {
        if (_watcher == null) return;
        _watcher.EnableRaisingEvents = false;
        _watcher.Created -= OnCreated;
        _watcher.Renamed -= OnRenamed;
        _watcher.Dispose();
        _watcher = null;
    }

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        if (_on && DownloadGate.IsCompletionRename(e.OldName, e.Name) && IsFile(e.FullPath)) Notify(e.FullPath);
    }

    private void OnCreated(object sender, FileSystemEventArgs e)
    {
        if (!_on || DownloadGate.IsTemp(e.Name) || !IsFile(e.FullPath)) return;
        // Новый файл с итоговым именем: может быть ещё пишется. Один замер размера сейчас и один через паузу.
        long before = SizeOf(e.FullPath);
        Timer? timer = null;
        timer = new Timer(_ =>
        {
            try { if (_on && DownloadGate.IsSettled(before, SizeOf(e.FullPath))) Notify(e.FullPath); }
            finally { timer?.Dispose(); }
        }, null, DownloadGate.SettleDelay, Timeout.InfiniteTimeSpan);
    }

    private static bool IsFile(string path) { try { return File.Exists(path); } catch { return false; } }
    private static long SizeOf(string path) { try { return new FileInfo(path).Length; } catch { return -1; } }

    private void Notify(string path)
    {
        if (!_gate.Accept(Path.GetFileName(path), DateTime.UtcNow)) return;
        _dispatcher.BeginInvoke(new Action(() =>
        {
            if (_disposed || !_on) return;
            try
            {
                var (title, body, glyph) = DownloadGate.Text(path);
                _queue.Enqueue(new IslandItem
                {
                    AppName = "Загрузки", Title = title, Body = body, Glyph = glyph, Priority = IslandPriority.Normal,
                    OnClick = () => Reveal(path),
                });
            }
            catch (Exception ex) { Log.Write($"download alert failed: {ex.Message}"); }
        }));
    }

    private static void Reveal(string path)
    {
        try
        {
            var psi = new ProcessStartInfo("explorer.exe");
            psi.ArgumentList.Add("/select," + path); // файл только показываем в проводнике, не запускаем
            Process.Start(psi);
        }
        catch (Exception ex) { Log.Write($"download reveal failed: {ex.Message}"); }
    }

    private static string? DownloadsFolder()
    {
        var id = FolderDownloads;
        if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p) != 0) return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid rfid, uint flags, IntPtr token, out IntPtr path);

    public void Dispose()
    {
        if (_disposed) return;
        _on = false;
        _disposed = true;
        StopWatching();
    }
}
