using System;

namespace DynamicIsland.Core;

/// <summary>
/// Игровая сессия: пока пилюля спрятана за полноэкранным окном одного и того же процесса — идёт сессия.
/// Чистый автомат: ведётся от уже существующего замера полноэкранного, своего таймера и опросов нет.
/// Имя ищется один раз на старте.
/// </summary>
public sealed class GameSession
{
    /// <summary>Короче этого сессией не считаем (случайный полноэкранный ролик, мимолётный запуск).</summary>
    public static readonly TimeSpan MinDuration = TimeSpan.FromMinutes(1);

    private int _pid;
    private TimeSpan _accum; // накоплено времени с игрой спереди (прошлые отрезки)
    private DateTime _since;  // начало текущего отрезка с игрой спереди
    private DateTime? _leftAt; // когда пилюля показалась (игра ушла из фокуса); null — игра в фокусе

    public bool Active { get; private set; }
    public string? Name { get; private set; }
    public DateTime? Start { get; private set; }

    public event Action<string, DateTime>? SessionStarted;
    public event Action<string, TimeSpan>? SessionEnded;

    /// <summary>Процесс текущей сессии (0 — сессии нет).</summary>
    public int Pid => _pid;

    /// <summary>Любое закрытие сессии, в том числе короче минуты (SessionEnded тогда не приходит) — чтобы освободить то, что держали на сессию.</summary>
    public event Action? Closed;

    /// <summary>Играли в этой сессии: только время, пока игра была спереди (alt-tab и пауза не считаются). Во время паузы не растёт.</summary>
    public TimeSpan Elapsed(DateTime now)
    {
        if (!Active) return TimeSpan.Zero;
        if (_leftAt != null) return _accum;
        return now > _since ? _accum + (now - _since) : _accum;
    }

    /// <summary>Paused изменился (true — игра ушла из фокуса, false — вернулась или сессия закончилась на паузе). Приходит на тике замера, без своего таймера.</summary>
    public event Action<bool>? PausedChanged;

    private void RaisePaused(bool paused) { try { PausedChanged?.Invoke(paused); } catch { } }

    /// <summary>Игра сейчас не спереди, ждём возврата (льгота).</summary>
    public bool Paused => Active && _leftAt != null;

    /// <summary>
    /// Очередной замер: hidden — пилюля спрятана полноэкранным (после дебаунса), pid — процесс переднего окна,
    /// alive(pid, сколько уже не в фокусе) — жив ли процесс игры (спрашивается только пока игра не спереди; null — считаем живым).
    /// Сессия идёт, пока процесс игры жив: уход из фокуса — пауза, другой полноэкранный процесс — новая сессия на месте старой.
    /// </summary>
    public void Next(bool hidden, int pid, Func<int, string?> nameOf, DateTime now, Func<int, TimeSpan, bool>? alive = null)
    {
        if (Active)
        {
            if (hidden && pid == _pid)
            {
                if (_leftAt != null) { _since = now; _leftAt = null; RaisePaused(false); } // вернулись — продолжаем
                return;
            }
            if (hidden) End(now); // другой полноэкранный процесс — старая закрывается по моменту ухода
            else
            {
                if (_leftAt == null) { _leftAt = now; _accum += now > _since ? now - _since : TimeSpan.Zero; RaisePaused(true); } // пауза
                bool live = true;
                try { live = alive?.Invoke(_pid, now - _leftAt.Value) ?? true; } catch { }
                if (live) return;
                End(now); // процесс игры завершился
            }
        }
        if (!Active && hidden && pid > 0) Begin(pid, nameOf, now);
    }

    /// <summary>Закрыть сессию (выключили настройку, выход из приложения): по моменту ухода из игры, если она на паузе.</summary>
    public void Reset(DateTime now)
    {
        if (Active) End(now);
    }

    private void Begin(int pid, Func<int, string?> nameOf, DateTime now)
    {
        string? n = null;
        try { n = nameOf(pid); } catch { }
        Name = string.IsNullOrWhiteSpace(n) ? "Игра" : n.Trim();
        _pid = pid;
        Start = now; _since = now; _accum = TimeSpan.Zero;
        Active = true;
        SessionStarted?.Invoke(Name, now);
    }

    private void End(DateTime at)
    {
        var name = Name!;
        var dur = Elapsed(at);
        bool wasPaused = _leftAt != null;
        Active = false; Name = null; Start = null; _pid = 0; _leftAt = null;
        if (wasPaused) RaisePaused(false); // сессия закончилась на паузе — Paused стал false
        try { Closed?.Invoke(); } catch { }
        if (dur >= MinDuration) SessionEnded?.Invoke(name, dur);
    }
}
