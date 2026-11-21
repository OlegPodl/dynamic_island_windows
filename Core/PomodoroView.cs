using System;

namespace DynamicIsland.Core;

/// <summary>Минуты работы и перерыва Pomodoro в настройках (TV-56): пределы, шаг кнопок «−/+», перевод в TimeSpan.</summary>
public static class PomodoroLimits
{
    public const int MinMinutes = 1, MaxMinutes = 180;
    public const int DefaultWorkMinutes = 25, DefaultBreakMinutes = 5;

    /// <summary>Минуты в пределах 1..180 (мусор из settings.json прижимается к границам).</summary>
    public static int Clamp(int minutes) => Math.Clamp(minutes, MinMinutes, MaxMinutes);

    /// <summary>Шаг кнопки: до 10 минут — по 1, дальше — до ближайших 5 (25 → 30, 30 → 25, 10 → 9, 9 → 8). Результат всегда в 1..180.</summary>
    public static int Step(int current, int direction)
    {
        int c = Clamp(current);
        int next;
        if (direction >= 0) next = c < 10 ? c + 1 : (c / 5 + 1) * 5;
        else next = c <= 10 ? c - 1 : (c - 1) / 5 * 5;
        return Clamp(next);
    }

    public static TimeSpan ToSpan(int minutes) => TimeSpan.FromMinutes(Clamp(minutes));
}

/// <summary>Тексты таймера Pomodoro для UI и уведомления об окончании фазы (без WPF — проверяется тестами).</summary>
public static class PomodoroView
{
    /// <summary>«25:00»; с часами — «1:05:00». Остаток округляется вверх до секунды, чтобы 00:00 было только в конце.</summary>
    public static string FormatRemaining(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        long s = (long)Math.Ceiling(t.TotalSeconds);
        long h = s / 3600, m = s / 60 % 60, sec = s % 60;
        return h > 0 ? $"{h}:{m:00}:{sec:00}" : $"{m:00}:{sec:00}";
    }

    public static string StateText(PomodoroState state, PomodoroPhase phase) => state switch
    {
        PomodoroState.Idle => "Не запущен",
        PomodoroState.Paused => phase == PomodoroPhase.Work ? "Работа · пауза" : "Перерыв · пауза",
        _ => phase == PomodoroPhase.Work ? "Работа" : "Перерыв",
    };

    /// <summary>Что показать, когда фаза закончилась: (заголовок, текст).</summary>
    public static (string Title, string Body) CompletedText(PomodoroPhase finished) =>
        finished == PomodoroPhase.Work
            ? ("Время отдохнуть", "Рабочая фаза закончилась — начался перерыв")
            : ("Пора за работу", "Перерыв закончился — началась рабочая фаза");

    /// <summary>Подпись главной кнопки: пока идёт — «Пауза», на паузе — «Продолжить», иначе «Старт».</summary>
    public static string MainButtonText(PomodoroState state) => state switch
    {
        PomodoroState.Running => "Пауза",
        PomodoroState.Paused => "Продолжить",
        _ => "Старт",
    };
}
