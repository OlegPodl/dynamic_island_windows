using System;

namespace DynamicIsland.Core;

/// <summary>Тексты секций вертикального хаба: уведомления и строка Pomodoro.</summary>
public static class HubSections
{
    /// <summary>Высота списка записей буфера в хабе (3 строки); при выключенном тексте хаб на столько ниже.</summary>
    public const double ClipTextHeight = 58;

    public static double ClipTextShrink(bool showText) => showText ? 0 : ClipTextHeight;

    /// <summary>Высота строки Pomodoro вместе с отступом; её прячем, если хаб не влезает в экран.</summary>
    public const double PomodoroRowHeight = 46;

    /// <summary>Минимальная высота страницы инструментов (3 ряда по 100 + листание 32): ниже хаб на ней не сжимаем.</summary>
    public const double ToolsPageMin = 332;

    /// <summary>Запас у краёв рабочей области, DIP.</summary>
    public const double ScreenMargin = 16;

    /// <summary>Сколько высоты доступно хабу: рабочая область минус отступ пилюли сверху и запас снизу.</summary>
    public static double Available(double workAreaHeight, double topOffset) => workAreaHeight - topOffset - ScreenMargin;

    /// <summary>Что показываем в главной странице хаба при нехватке высоты экрана.</summary>
    public readonly record struct HubFit(bool ClipText, bool Pomodoro);

    /// <summary>
    /// Автосжатие: <paramref name="full"/> — высота хаба с текстом буфера и строкой Pomodoro. Не влезает — сначала прячем
    /// список буфера (остаётся «Буфер · N»), потом строку Pomodoro. Выключенный пользователем текст буфера остаётся выключенным.
    /// </summary>
    public static HubFit Fit(double available, double full, bool showText)
    {
        double h = full - ClipTextShrink(showText);
        if (h <= available) return new(showText, true);
        h -= showText ? ClipTextHeight : 0;
        if (h <= available) return new(false, true);
        return new(false, false);
    }

    public static bool NotifClearEnabled(int count) => count > 0;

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
