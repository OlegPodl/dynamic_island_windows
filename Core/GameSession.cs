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

    public bool Active { get; private set; }
    public string? Name { get; private set; }
    public DateTime? Start { get; private set; }

    public event Action<string, DateTime>? SessionStarted;
    public event Action<string, TimeSpan>? SessionEnded;

    public TimeSpan Elapsed(DateTime now) => Active && Start is { } s ? (now > s ? now - s : TimeSpan.Zero) : TimeSpan.Zero;

    /// <summary>Очередной замер: hidden — пилюля спрятана полноэкранным (после дебаунса), pid — процесс переднего окна.</summary>
    public void Next(bool hidden, int pid, Func<int, string?> nameOf, DateTime now)
    {
        if (Active && (!hidden || pid != _pid)) End(now);
        if (!Active && hidden && pid > 0) Begin(pid, nameOf, now);
    }

    /// <summary>Закрыть сессию (выключили настройку, выход из приложения).</summary>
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
        Start = now;
        Active = true;
        SessionStarted?.Invoke(Name, now);
    }

    private void End(DateTime now)
    {
        var name = Name!;
        var dur = now - Start!.Value;
        Active = false; Name = null; Start = null; _pid = 0;
        if (dur >= MinDuration) SessionEnded?.Invoke(name, dur);
    }
}
