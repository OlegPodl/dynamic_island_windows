using System;

namespace DynamicIsland.Core;

/// <summary>Тексты секций вертикального хаба: уведомления и строка Pomodoro.</summary>
public static class HubSections
{
    /// <summary>Высота списка записей буфера в хабе (3 строки); при выключенном тексте хаб на столько ниже.</summary>
    public const double ClipTextHeight = 58;

    public static double ClipTextShrink(bool showText) => showText ? 0 : ClipTextHeight;

    public static string NotifHeader(int count) => count == 0 ? "Уведомления" : "Уведомления · " + count;

    /// <summary>«Приложение · заголовок»; пустой заголовок или приложение не оставляют лишний разделитель.</summary>
    public static string NotifTitle(string app, string title)
    {
        app = (app ?? "").Trim(); title = (title ?? "").Trim();
        if (app.Length == 0) return title;
        if (title.Length == 0) return app;
        return app + " · " + title;
    }

    public readonly record struct PomodoroRowView(string Text, string PauseLabel);

    /// <summary>Строка таймера: свободен — «Pomodoro»; идёт — остаток и фаза; пауза — остаток и «Продолжить».</summary>
    public static PomodoroRowView PomodoroRow(PomodoroState state, PomodoroPhase phase, TimeSpan remaining)
    {
        if (state == PomodoroState.Idle) return new("Pomodoro", "Пауза");
        var left = PomodoroView.FormatRemaining(remaining);
        var what = phase == PomodoroPhase.Work ? "Фокус" : "Перерыв";
        return state == PomodoroState.Paused
            ? new($"{what} · {left} · пауза", "Продолжить")
            : new($"{what} · {left}", "Пауза");
    }
}
