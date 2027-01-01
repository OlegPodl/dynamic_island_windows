using System;
using System.IO;
using System.Runtime.InteropServices;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using Microsoft.Win32;

namespace DynamicIsland.Services;

/// <summary>
/// Экранное время: один SetWinEventHook на смену активного окна, без опроса и таймеров. Имя берётся из exe процесса,
/// заголовки окон не читаются. Пауза — блокировка и сон (события ОС); простой считается по GetLastInputInfo в момент события.
/// Запись на диск — при блокировке/сне/выходе и на смене окна не чаще раза в пять минут.
/// </summary>
public sealed class ScreenTimeService : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
    public static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(5);

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    private readonly object _gate = new();
    private readonly string _path;
    private readonly Func<string?, bool> _isPlayer;
    private readonly Func<int, bool> _isGamePid;
    private ScreenTimeLog _log;
    private ScreenTimeTracker _tracker;
    private Native.WinEventDelegate? _proc;
    private IntPtr _hook;
    private DateTime _lastSave = DateTime.MinValue;
    private bool _on, _disposed;
    private int _curPid;
    private System.Threading.Timer? _idleTimer;

    /// <param name="isPlayer">Идёт ли воспроизведение в окне этого exe (SMTC Playing у его приложения или полноэкранное видео) — тогда простой без ввода считается.</param>
    /// <param name="isGamePid">Окно этого процесса — активная игровая сессия TV-111 (время игры берётся из сессии).</param>
    public ScreenTimeService(Func<string?, bool> isPlayer, Func<int, bool> isGamePid)
        : this(PathFor(BenchMode.IsOn), isPlayer, isGamePid) { }

    internal ScreenTimeService(string path, Func<string?, bool> isPlayer, Func<int, bool> isGamePid)
    {
        _path = path; _isPlayer = isPlayer; _isGamePid = isGamePid;
        _log = Load(path);
        _tracker = new ScreenTimeTracker(_log);
    }

    internal static string PathFor(bool bench) => bench
        ? Path.Combine(BenchMode.Dir, "screentime.json")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamicIsland", "screentime.json");

    public bool Enabled { get { lock (_gate) return _on; } }

    /// <summary>Рейтинг приложений или игр за days дней (1 — сегодня, 7 — неделя).</summary>
    public System.Collections.Generic.List<ScreenTimeRow> Top(int days, bool games, int top)
    {
        lock (_gate) { if (_on) _tracker.Checkpoint(DateTime.Now, IdleTime.Get(), _isPlayer(_tracker.Current)); ArmIdle(); return _log.Top(DateTime.Now, days, games, top); }
    }

    /// <summary>Всего секунд за days дней.</summary>
    public long Total(int days) { lock (_gate) { if (_on) _tracker.Checkpoint(DateTime.Now, IdleTime.Get(), _isPlayer(_tracker.Current)); ArmIdle(); return _log.Total(DateTime.Now, days); } }

    /// <summary>Включить/выключить учёт (по умолчанию включён). Выключение закрывает отрезок и снимает хук и подписки.</summary>
    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_disposed || enabled == _on) return;
            _on = enabled;
            if (enabled && BenchMode.DemoOn) return; // TV-179: демо-журнал из файла, слежения за окнами нет
            if (enabled)
            {
                _proc = OnForeground;
                _hook = Native.SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0,
                    WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
                if (_hook == IntPtr.Zero) Log.Write("screentime: foreground hook failed");
                SystemEvents.SessionSwitch += OnSession;
                SystemEvents.PowerModeChanged += OnPower;
                var fg = ForegroundPid.Get();
                _curPid = fg;
                _tracker.Resume(NameOf(fg), DateTime.Now, fg > 0 && _isGamePid(fg)); ArmIdle();
            }
            else
            {
                Stop();
                Flush(true);
            }
        }
    }

    /// <summary>Игровая сессия началась (App: Session.SessionStarted).</summary>
    public void OnGameStarted()
    {
        lock (_gate) { if (_on) _tracker.MarkGame(DateTime.Now, IdleTime.Get(), false); ArmIdle(); }
    }

    /// <summary>Игровая сессия закончилась (App: Session.SessionEnded).</summary>
    public void OnGameEnded(string name, TimeSpan played)
    {
        lock (_gate)
        {
            if (!_on) return;
            _tracker.GameEnded(name, played, DateTime.Now);
            Flush(false);
        }
    }

    /// <summary>Очистить всю статистику (кнопка в настройках).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _log.Clear();
            Save();
            if (_on) _tracker.Checkpoint(DateTime.Now, IdleTime.Get(), false); ArmIdle();
        }
    }

    private void OnForeground(IntPtr h, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        try
        {
            if (hwnd == IntPtr.Zero) return;
            GetWindowThreadProcessId(hwnd, out uint upid);
            int pid = (int)upid;
            var name = NameOf(pid);
            lock (_gate)
            {
                if (!_on || _disposed) return;
                var now = DateTime.Now;
                _tracker.Foreground(name, now, IdleTime.Get(), _isPlayer(_tracker.Current), pid > 0 && _isGamePid(pid)); ArmIdle();
                _curPid = pid;
                Flush(false);
            }
        }
        catch (Exception ex) { Log.Write($"screentime foreground failed: {ex.GetType().Name}"); }
    }

    private void OnSession(object? s, SessionSwitchEventArgs e)
    {
        try
        {
            lock (_gate)
            {
                if (!_on || _disposed) return;
                if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
                { _tracker.Pause(DateTime.Now, IdleTime.Get(), false); DisarmIdle(); Flush(true); }
                else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
                { int fg = ForegroundPid.Get(); _curPid = fg; _tracker.Resume(NameOf(fg), DateTime.Now, fg > 0 && _isGamePid(fg)); ArmIdle(); }
            }
        }
        catch (Exception ex) { Log.Write($"screentime session failed: {ex.GetType().Name}"); }
    }

    private void OnPower(object? s, PowerModeChangedEventArgs e)
    {
        try
        {
            lock (_gate)
            {
                if (!_on || _disposed) return;
                if (e.Mode == PowerModes.Suspend) { _tracker.Pause(DateTime.Now, IdleTime.Get(), false); DisarmIdle(); Flush(true); }
                else if (e.Mode == PowerModes.Resume) { int fg = ForegroundPid.Get(); _curPid = fg; _tracker.Resume(NameOf(fg), DateTime.Now, fg > 0 && _isGamePid(fg)); ArmIdle(); }
            }
        }
        catch (Exception ex) { Log.Write($"screentime power failed: {ex.GetType().Name}"); }
    }

    /// <summary>
    /// Одноразовый таймер на IdleLimit, пока окно спереди: единственное, что видит простой до клика (клик обнуляет GetLastInputInfo).
    /// Не опрос: на смене окна и сохранении переустанавливается, при простое и паузе не повторяется. Под _gate.
    /// </summary>
    private void ArmIdle()
    {
        if (!_on || _disposed || _tracker.Current == null) return; // на паузе (блокировка/сон) таймер не нужен
        _idleTimer ??= new System.Threading.Timer(_ => OnIdleTick(), null, System.Threading.Timeout.InfiniteTimeSpan, System.Threading.Timeout.InfiniteTimeSpan);
        _idleTimer.Change(ScreenTimeTracker.IdleLimit, System.Threading.Timeout.InfiniteTimeSpan);
    }

    private void DisarmIdle() => _idleTimer?.Change(System.Threading.Timeout.InfiniteTimeSpan, System.Threading.Timeout.InfiniteTimeSpan);

    private void OnIdleTick()
    {
        try
        {
            lock (_gate)
            {
                if (!_on || _disposed) return;
                if (_tracker.Sample(DateTime.Now, IdleTime.Get(), _isPlayer(_tracker.Current))) ArmIdle();
            }
        }
        catch (Exception ex) { Log.Write($"screentime idle failed: {ex.GetType().Name}"); }
    }

    private static string? NameOf(int pid)
    {
        var path = FullscreenState.ImagePath(pid);
        return string.IsNullOrEmpty(path) ? null : Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>Записать на диск: force — сразу, иначе не чаще SaveEvery и только если есть изменения. Под _gate.</summary>
    private void Flush(bool force)
    {
        var now = DateTime.Now;
        if (!force && (now - _lastSave < SaveEvery)) return;
        if (_on) _tracker.Checkpoint(now, IdleTime.Get(), !force && _isPlayer(_tracker.Current)); ArmIdle(); // force идёт с потока SystemEvents: SMTC не трогаем
        if (!_tracker.Dirty && !force) return;
        _log.Prune(now);
        Save();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, _log.ToJson());
            File.Move(tmp, _path, true);
            _tracker.MarkClean();
            _lastSave = DateTime.Now;
        }
        catch (Exception ex) { Log.Write($"screentime save failed: {ex.GetType().Name}"); }
    }

    private static ScreenTimeLog Load(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length > ScreenTimeLog.MaxFileBytes) return new ScreenTimeLog();
            return ScreenTimeLog.FromJson(File.ReadAllText(path));
        }
        catch { return new ScreenTimeLog(); }
    }

    private void Stop()
    {
        if (_hook != IntPtr.Zero) { Native.UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
        _proc = null;
        _idleTimer?.Dispose(); _idleTimer = null;
        SystemEvents.SessionSwitch -= OnSession;
        SystemEvents.PowerModeChanged -= OnPower;
        _tracker.Pause(DateTime.Now, IdleTime.Get(), false); DisarmIdle();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_on) { _on = false; Stop(); Flush(true); }
            _disposed = true;
        }
    }
}
