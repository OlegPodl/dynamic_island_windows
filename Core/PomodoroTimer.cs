using System;
using System.Threading;

namespace DynamicIsland.Core;

public enum PomodoroPhase { Work, Break }

public enum PomodoroState { Idle, Running, Paused }

/// <summary>Кто будит таймер по сроку. В приложении — один System.Threading.Timer, в тестах — подставка.</summary>
public interface IWakeScheduler
{
    /// <summary>Один раз вызвать callback через delay. Dispose отменяет.</summary>
    IDisposable Schedule(TimeSpan delay, Action callback);
}

internal sealed class ThreadingWakeScheduler : IWakeScheduler
{
    public IDisposable Schedule(TimeSpan delay, Action callback) =>
        new Timer(_ => callback(), null, delay, Timeout.InfiniteTimeSpan);
}

/// <summary>
/// Таймер Pomodoro без поллинга: пока идёт отсчёт, существует один одноразовый таймер до срока фазы.
/// В паузе и простое таймеров нет вообще. UI сам решает, как часто перерисовывать Remaining
/// (раз в секунду, пока пилюля раскрыта) — ядро его не будит.
/// Работа и перерыв чередуются сами; Completed срабатывает при каждом окончании фазы.
/// Все публичные методы потокобезопасны; события вызываются вне блокировки в потоке таймера или вызывающего.
/// </summary>
public sealed class PomodoroTimer : IDisposable
{
    public static readonly TimeSpan DefaultWork = TimeSpan.FromMinutes(25);
    public static readonly TimeSpan DefaultBreak = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MaxPhase = TimeSpan.FromHours(12);

    private readonly object _lock = new();
    private readonly IWakeScheduler _scheduler;
    private readonly Func<DateTime> _now;
    private IDisposable? _wake;
    private DateTime _deadline;
    private TimeSpan _left;
    private int _generation; // устаревший будильник (гонка Cancel/срабатывание) ничего не делает

    public TimeSpan WorkLength { get; private set; } = DefaultWork;
    public TimeSpan BreakLength { get; private set; } = DefaultBreak;
    public PomodoroPhase Phase { get; private set; } = PomodoroPhase.Work;
    public PomodoroState State { get; private set; } = PomodoroState.Idle;

    /// <summary>Любая смена состояния/фазы — повод перерисовать.</summary>
    public event Action? Changed;

    /// <summary>Фаза закончилась (аргумент — какая). Следующая фаза уже запущена.</summary>
    public event Action<PomodoroPhase>? Completed;

    public PomodoroTimer() : this(new ThreadingWakeScheduler(), null) { }

    internal PomodoroTimer(IWakeScheduler scheduler, Func<DateTime>? now)
    {
        _scheduler = scheduler;
        _now = now ?? (() => DateTime.UtcNow);
    }

    /// <summary>Сколько осталось в текущей фазе. В простое — вся длина рабочей фазы.</summary>
    public TimeSpan Remaining
    {
        get
        {
            lock (_lock)
            {
                return State switch
                {
                    PomodoroState.Running => Max0(_deadline - _now()),
                    PomodoroState.Paused => _left,
                    _ => WorkLength,
                };
            }
        }
    }

    /// <summary>Длины фаз; вне (0, 12 ч] — ArgumentOutOfRange. Действует со следующей фазы или со следующего Start.</summary>
    public void Configure(TimeSpan work, TimeSpan breakLength)
    {
        Check(work); Check(breakLength);
        lock (_lock) { WorkLength = work; BreakLength = breakLength; }
        Changed?.Invoke();
    }

    /// <summary>Начать с рабочей фазы (из любого состояния).</summary>
    public void Start()
    {
        lock (_lock)
        {
            Phase = PomodoroPhase.Work;
            Begin(WorkLength);
        }
        Changed?.Invoke();
    }

    public void Pause()
    {
        lock (_lock)
        {
            if (State != PomodoroState.Running) return;
            _left = Max0(_deadline - _now());
            Disarm();
            State = PomodoroState.Paused;
        }
        Changed?.Invoke();
    }

    public void Resume()
    {
        lock (_lock)
        {
            if (State != PomodoroState.Paused) return;
            Begin(_left);
        }
        Changed?.Invoke();
    }

    /// <summary>Остановить и вернуться в простое (таймеров не остаётся).</summary>
    public void Cancel()
    {
        lock (_lock)
        {
            if (State == PomodoroState.Idle) return;
            Disarm();
            State = PomodoroState.Idle;
            Phase = PomodoroPhase.Work;
        }
        Changed?.Invoke();
    }

    public void Dispose() { lock (_lock) Disarm(); }

    private void Begin(TimeSpan length)
    {
        Disarm();
        _deadline = _now() + length;
        State = PomodoroState.Running;
        int gen = _generation;
        _wake = _scheduler.Schedule(length, () => OnWake(gen));
    }

    private void OnWake(int gen)
    {
        PomodoroPhase finished;
        lock (_lock)
        {
            if (gen != _generation || State != PomodoroState.Running) return;
            finished = Phase;
            Phase = finished == PomodoroPhase.Work ? PomodoroPhase.Break : PomodoroPhase.Work;
            Begin(Phase == PomodoroPhase.Work ? WorkLength : BreakLength);
        }
        Completed?.Invoke(finished);
        Changed?.Invoke();
    }

    private void Disarm()
    {
        _generation++;
        _wake?.Dispose();
        _wake = null;
    }

    private static TimeSpan Max0(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t;

    private static void Check(TimeSpan t)
    {
        if (t <= TimeSpan.Zero || t > MaxPhase) throw new ArgumentOutOfRangeException(nameof(t));
    }
}
