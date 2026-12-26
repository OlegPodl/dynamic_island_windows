using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using Windows.Storage;
using Windows.Storage.Search;

namespace DynamicIsland.Services;

/// <summary>
/// Ядро «Пуск»-поиска пилюли. Интерфейс для экрана:
///  • <see cref="SearchAsync"/> — приложения (по списку оболочки) и файлы (по индексу Windows Search) по запросу;
///  • <see cref="Launch"/> — запуск приложения из найденного (id проверяется по текущему списку, чужой id не запускается);
///  • <see cref="OpenFile"/> — открыть найденный файл/папку, только путь из последнего результата.
/// Своего индекса нет. Список приложений читается при первом поиске (100–300 мс) и держится в памяти; сбрасывается, когда
/// меняются папки меню «Пуск» (FileSystemWatcher, событие) или прошло <see cref="MaxAge"/>. Пока Start не открывали — ни потока, ни слежения.
/// </summary>
public sealed class StartService : IDisposable
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);
    private readonly object _lock = new();
    private List<StartApp>? _apps;
    private DateTime _loadedUtc;
    private Task<List<StartApp>>? _loading;
    private readonly List<FileSystemWatcher> _watchers = new();
    private HashSet<string> _lastFiles = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;
    private readonly IdleSnapshot<string> _desktop;

    private static readonly string Explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    public StartService() { _desktop = new IdleSnapshot<string>(DesktopShortcutPaths); }

    public sealed record Result(IReadOnlyList<StartApp> Apps, IReadOnlyList<StartFile> Files);

    /// <summary>Приложения и файлы по запросу. Пустой запрос — пустой результат. Файлы — до <paramref name="maxFiles"/>, отдельный поиск, ошибки индекса дают пустой список.</summary>
    public async Task<Result> SearchAsync(string? query, int maxApps = 6, int maxFiles = 6, CancellationToken ct = default)
    {
        var all = await GetAppsAsync().ConfigureAwait(false);
        var apps = StartSearch.Rank(all, query, maxApps);
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<StartFile> files = Array.Empty<StartFile>();
        if (maxFiles > 0)
        {
            // ярлыки Рабочего стола (индекс их не отдаёт) — первыми, не больше половины строк; остальное — файлы индекса
            var links = StartSearch.RankShortcuts(_desktop.Get(Environment.TickCount64), query, all.Select(a => a.Name), Math.Max(1, maxFiles / 2));
            var found = await FindFilesAsync(query, maxFiles, ct).ConfigureAwait(false);
            files = links.Concat(found.Where(f => !links.Any(l => string.Equals(l.Path, f.Path, StringComparison.OrdinalIgnoreCase)))).Take(maxFiles).ToList();
        }
        lock (_lock) _lastFiles = new HashSet<string>(files.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
        return new Result(apps, files);
    }

    /// <summary>Папки Рабочего стола: свой и общий.</summary>
    private static string[] DesktopDirs() => new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
    };

    /// <summary>Ярлыки .lnk/.url прямо на Рабочем столе (без вложенных папок, без разбора содержимого и цели). Пару десятков имён; снимок держит IdleSnapshot на время набора запроса, без слежения.</summary>
    private static IReadOnlyList<string> DesktopShortcutPaths()
    {
        var list = new List<string>();
        foreach (var dir in DesktopDirs())
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                foreach (var f in Directory.EnumerateFiles(dir)) if (StartSearch.IsShortcutFile(f)) list.Add(f);
            }
            catch (Exception ex) { Log.Write("start: desktop list failed: " + ex.GetType().Name); }
        }
        return list;
    }

    private Task<List<StartApp>> GetAppsAsync()
    {
        lock (_lock)
        {
            if (_disposed) return Task.FromResult(new List<StartApp>());
            if (_apps != null && DateTime.UtcNow - _loadedUtc < MaxAge) return Task.FromResult(_apps);
            return _loading ??= LoadAsync();
        }
    }

    private Task<List<StartApp>> LoadAsync()
    {
        var tcs = new TaskCompletionSource<List<StartApp>>();
        var t = new Thread(() =>
        {
            List<StartApp> list;
            try { list = AppsFolder.Enumerate(); }
            catch (Exception ex) { Log.Write("start: apps list failed: " + ex.GetType().Name); list = new(); }
            lock (_lock)
            {
                _apps = list; _loadedUtc = DateTime.UtcNow; _loading = null;
                if (!_disposed) EnsureWatchers();
            }
            tcs.SetResult(list);
        }) { IsBackground = true, Name = "start-apps" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }

    private void EnsureWatchers()
    {
        if (_watchers.Count > 0) return;
        foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) })
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                var w = new FileSystemWatcher(dir) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName, InternalBufferSize = 4096 };
                FileSystemEventHandler h = (_, _) => Invalidate();
                w.Created += h; w.Deleted += h; w.Renamed += (_, _) => Invalidate();
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception ex) { Log.Write("start: watcher failed: " + ex.GetType().Name); }
        }
    }

    /// <summary>Список устарел (установили или удалили программу): следующий поиск прочитает его заново.</summary>
    public void Invalidate() { lock (_lock) _apps = null; }

    private static async Task<IReadOnlyList<StartFile>> FindFilesAsync(string? query, int max, CancellationToken ct)
    {
        var filter = StartSearch.FileQuery(query);
        var home = Environment.GetEnvironmentVariable("USERPROFILE");
        if (filter == null || string.IsNullOrEmpty(home)) return Array.Empty<StartFile>();
        try
        {
            var o = new QueryOptions { FolderDepth = FolderDepth.Deep, IndexerOption = IndexerOption.OnlyUseIndexer, UserSearchFilter = filter };
            o.SortOrder.Clear();
            o.SortOrder.Add(new SortEntry { PropertyName = "System.DateModified", AscendingOrder = false });
            var dir = await StorageFolder.GetFolderFromPathAsync(home).AsTask(ct).ConfigureAwait(false);
            var items = await dir.CreateItemQueryWithOptions(o).GetItemsAsync(0, (uint)Math.Min(max * 3, 60)).AsTask(ct).ConfigureAwait(false);
            return items.Where(i => StartSearch.IsUsefulFile(i.Path))
                .Select(i => new StartFile(SafeText.Clean(i.Name, 128), i.Path, i.IsOfType(StorageItemTypes.Folder)))
                .Where(f => f.Name.Length > 0).Take(max).ToList();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Write("start: file search failed: " + ex.GetType().Name); return Array.Empty<StartFile>(); }
    }

    /// <summary>Запускает приложение. Только то, что есть в текущем списке оболочки; false — нет такого или id не годится.</summary>
    public bool Launch(StartApp app)
    {
        List<StartApp>? apps;
        lock (_lock) apps = _apps;
        if (apps == null || !apps.Any(a => string.Equals(a.Id, app.Id, StringComparison.OrdinalIgnoreCase))) return false;
        if (StartSearch.LaunchArgument(app.Id) is not { } arg) return false;
        try
        {
            Log.Write("start: launch app"); // имя и id не пишем
            Process.Start(new ProcessStartInfo(Explorer, arg) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) { Log.Write("start: launch failed: " + ex.GetType().Name); return false; }
    }

    /// <summary>Открывает файл или папку из последнего результата поиска (иной путь не принимается).</summary>
    public bool OpenFile(StartFile file)
    {
        bool known;
        lock (_lock) known = _lastFiles.Contains(file.Path);
        if (!known || !StartSearch.IsUsefulFile(file.Path)) return false;
        try
        {
            if (!file.IsFolder && StartSearch.IsDesktopShortcut(file.Path, DesktopDirs()))
            {
                // ярлык Рабочего стола — как двойной щелчок по нему: запускается сам ярлык (оболочкой), цель мы не разбираем и не запускаем напрямую
                Log.Write("start: open desktop shortcut"); // имя и путь не пишем
                Process.Start(new ProcessStartInfo(file.Path) { UseShellExecute = true });
                return true;
            }
            if (!file.IsFolder && !StartSearch.IsSafeToOpen(file.Path))
            {
                // не из списка безопасных типов: не выполняем, показываем в проводнике
                Process.Start(new ProcessStartInfo(Explorer) { UseShellExecute = false, ArgumentList = { "/select," + file.Path } });
                return true;
            }
            Process.Start(new ProcessStartInfo(file.Path) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) { Log.Write("start: open failed: " + ex.GetType().Name); return false; }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true; _apps = null;
            foreach (var w in _watchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
            _watchers.Clear();
        }
    }
}
