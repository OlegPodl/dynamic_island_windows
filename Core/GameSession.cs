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

    /// <summary>Alt-tab из игры не рвёт сессию: возврат того же процесса в течение этого времени продолжает её.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(10);

    private int _pid;
    private TimeSpan _accum; // накоплено времени с игрой спереди (прошлые отрезки)
    private DateTime _since;  // начало текущего отрезка с игрой спереди
    private DateTime? _leftAt; // когда пилюля показалась (игра ушла из фокуса); null — игра в фокусе

    public bool Active { get; private set; }
    public string? Name { get; private set; }
    public DateTime? Start { get; private set; }

    public event Action<string, DateTime>? SessionStarted;
    public event Action<string, TimeSpan>? SessionEnded;

    /// <summary>Играли в этой сессии: только время, пока игра была спереди (alt-tab и пауза не считаются). Во время паузы не растёт.</summary>
    public TimeSpan Elapsed(DateTime now)
    {
        if (!Active) return TimeSpan.Zero;
        if (_leftAt != null) return _accum;
        return now > _since ? _accum + (now - _since) : _accum;
    }

    /// <summary>Игра сейчас не спереди, ждём возврата (льгота).</summary>
    public bool Paused => Active && _leftAt != null;

    /// <summary>Очередной замер: hidden — пилюля спрятана полноэкранным (после дебаунса), pid — процесс переднего окна.</summary>
    public void Next(bool hidden, int pid, Func<int, string?> nameOf, DateTime now)
    {
        if (Active)
        {
            bool back = hidden && pid == _pid;
            if (back && (_leftAt is not { } l0 || now - l0 <= Grace)) { if (_leftAt != null) _since = now; _leftAt = null; return; } // игра в фокусе или вернулись в льготу
            if (!back && !hidden)
            {
                if (_leftAt == null) { _leftAt = now; _accum += now > _since ? now - _since : TimeSpan.Zero; }
                if (now - _leftAt.Value <= Grace) return; // ждём возврата, сессия идёт
            }
            End(_leftAt ?? now); // конец — по моменту ухода, не по концу льготы
        }
        if (!Active && hidden && pid > 0) Begin(pid, nameOf, now);
    }

    /// <summary>Закрыть сессию (выключили настройку, выход из приложения).</summary>
    public void Reset(DateTime now)
    {
        if (Active) End(_leftAt ?? now);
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
        Active = false; Name = null; Start = null; _pid = 0; _leftAt = null;
        if (dur >= MinDuration) SessionEnded?.Invoke(name, dur);
    }
}
