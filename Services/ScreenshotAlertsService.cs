using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>
/// «Скриншот скопирован / сохранён» (TV-48). Буфер: слушатель WM_CLIPBOARDUPDATE в своём окне только для сообщений
/// (чтобы не делить регистрацию с историей буфера); буфер НЕ открываем — спрашиваем лишь, есть ли в нём картинка.
/// Папка: FileSystemWatcher на «Изображения\Снимки экрана», только новые файлы-картинки, содержимое не читаем.
/// Выключено — ни слушателя, ни наблюдателя, ни окна. Ни таймеров, ни опроса. Создавать и Dispose в UI-потоке.
/// </summary>
public sealed class ScreenshotAlertsService : IDisposable
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const uint CF_BITMAP = 2, CF_DIB = 8, CF_DIBV5 = 17;
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private readonly IslandQueue _queue;
    private readonly Dispatcher _dispatcher;
    private readonly ShotAlertGate _gate = new();
    private HwndSource? _window;
    private FileSystemWatcher? _watcher;
    private bool _on, _disposed;

    public ScreenshotAlertsService(IslandQueue queue, Dispatcher dispatcher)
    {
        _queue = queue; _dispatcher = dispatcher;
    }

    /// <summary>Включить/выключить из настроек (ShowScreenshotAlerts). Выключено — всё снято.</summary>
    public void SetEnabled(bool enabled)
    {
        if (_disposed || enabled == _on) return;
        _on = enabled;
        if (enabled) { StartClipboard(); StartFolder(); }
        else Stop();
    }

    private void StartClipboard()
    {
        try
        {
            var p = new HwndSourceParameters("DynamicIslandShotClip") { ParentWindow = HWND_MESSAGE, Width = 0, Height = 0, WindowStyle = 0 };
            _window = new HwndSource(p);
            _window.AddHook(WndProc);
            if (!AddClipboardFormatListener(_window.Handle)) Log.Write("screenshot: clipboard listener not registered");
        }
        catch (Exception ex) { Log.Write($"screenshot clipboard start failed: {ex.Message}"); }
    }

    private void StartFolder()
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
            if (!Directory.Exists(dir)) return; // папки нет — файловых скриншотов у пользователя нет
            _watcher = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName, EnableRaisingEvents = false };
            _watcher.Created += OnCreated;
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log.Write($"screenshot watcher failed: {ex.Message}"); }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE && _on && ShotAlertGate.IsScreenshotClip(HasImage(), HasFileGroupDescriptor()) && _gate.Accept(DateTime.UtcNow))
            Enqueue(ShotAlert.Copied, null);
        return IntPtr.Zero;
    }

    private static bool HasImage() =>
        IsClipboardFormatAvailable(CF_DIB) || IsClipboardFormatAvailable(CF_DIBV5) || IsClipboardFormatAvailable(CF_BITMAP);

    // Формат регистрируется по имени (идентификатор один на систему); буфер при этом не открывается
    private static readonly uint CF_FILEGROUPDESCRIPTORW = RegisterClipboardFormat("FileGroupDescriptorW");
    private static bool HasFileGroupDescriptor() => CF_FILEGROUPDESCRIPTORW != 0 && IsClipboardFormatAvailable(CF_FILEGROUPDESCRIPTORW);

    private void OnCreated(object sender, FileSystemEventArgs e)
    {
        if (!_on || !ShotAlertGate.IsScreenshotFile(e.Name) || !_gate.Accept(DateTime.UtcNow)) return;
        Enqueue(ShotAlert.Saved, e.FullPath);
    }

    private void Enqueue(ShotAlert kind, string? path)
    {
        _dispatcher.BeginInvoke(new Action(() =>
        {
            if (_disposed || !_on) return;
            try
            {
                var (title, body, glyph) = ShotAlertGate.Text(kind, path);
                _queue.Enqueue(new IslandItem
                {
                    AppName = "Скриншот", Title = title, Body = body, Glyph = glyph, Priority = IslandPriority.Normal,
                    OnClick = path == null ? null : () => Reveal(path),
                });
            }
            catch (Exception ex) { Log.Write($"screenshot alert failed: {ex.Message}"); }
        }));
    }

    private static void Reveal(string path)
    {
        try
        {
            var psi = new ProcessStartInfo("explorer.exe");
            psi.ArgumentList.Add("/select," + path);
            Process.Start(psi);
        }
        catch (Exception ex) { Log.Write($"screenshot reveal failed: {ex.Message}"); }
    }

    private void Stop()
    {
        if (_watcher != null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Created -= OnCreated;
            _watcher.Dispose();
            _watcher = null;
        }
        if (_window != null)
        {
            try { RemoveClipboardFormatListener(_window.Handle); } catch { }
            _window.RemoveHook(WndProc);
            _window.Dispose();
            _window = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _on = false;
        _disposed = true;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsClipboardFormatAvailable(uint format);
}
