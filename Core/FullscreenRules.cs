using System;

namespace DynamicIsland.Core;

/// <summary>Прямоугольник в пикселях экрана (правая/нижняя граница не включаются, как у RECT).</summary>
public readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    public bool Covers(ScreenRect r) => Left <= r.Left && Top <= r.Top && Right >= r.Right && Bottom >= r.Bottom;
}

/// <summary>
/// Когда прятать пилюлю за полноэкранным. Система (SHQueryUserNotificationState) отвечает «занят» и тогда,
/// когда полноэкранного на мониторе пилюли нет — пилюля мигала на 2–4 с в случайные моменты. Поэтому ответу системы
/// верим, только если переднее окно правда закрывает весь монитор пилюли и это не рабочий стол/панель задач/сама пилюля.
/// Чистые правила — покрыты тестами.
/// </summary>
public static class FullscreenRules
{
    /// <summary>QUERY_USER_NOTIFICATION_STATE: 2 — полноэкранное, 3 — Direct3D-полноэкранное, 4 — режим презентации.</summary>
    public const int Busy = 2, D3DFullScreen = 3, Presentation = 4;

    /// <summary>Окна оболочки, которые бывают «во весь экран», но полноэкранным приложением не являются.</summary>
    private static readonly string[] ShellClasses = { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };

    /// <summary>Сколько замеров подряд (по 2 с) система должна говорить «занят», прежде чем пилюля спрячется.</summary>
    public const int HideAfterSamples = 2;

    public static bool IsBusyState(int state) => state is Busy or D3DFullScreen or Presentation;

    /// <summary>Прятать ли пилюлю по одному замеру. foregroundIsBrowser — переднее окно браузер и включено «не прятать в браузере» (режим презентации это не отменяет).</summary>
    public static bool ShouldHide(int state, ScreenRect foreground, ScreenRect pillMonitor, string? foregroundClass, bool foregroundIsOwn, bool foregroundIsBrowser = false)
    {
        if (!IsBusyState(state)) return false;
        if (state == Presentation) return true; // режим презентации включают руками — верим без окна
        if (foregroundIsOwn) return false;
        if (foregroundClass != null && Array.IndexOf(ShellClasses, foregroundClass) >= 0) return false;
        if (foregroundIsBrowser) return false;
        return foreground.Covers(pillMonitor);
    }
}

/// <summary>Скрытие после <see cref="FullscreenRules.HideAfterSamples"/> замеров «прятать» подряд; показ — сразу по первому «не прятать».</summary>
public sealed class FullscreenDebounce
{
    private int _run;

    public bool Hidden { get; private set; }

    /// <summary>Очередной замер. Возвращает новое значение Hidden.</summary>
    public bool Next(bool hide)
    {
        _run = hide ? _run + 1 : 0;
        Hidden = _run >= FullscreenRules.HideAfterSamples;
        return Hidden;
    }

    public void Reset() { _run = 0; Hidden = false; }
}
