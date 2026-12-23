using System;

namespace DynamicIsland.Core;

/// <summary>
/// Чистая логика миниатюры окна видео: какое окно считать PiP, какие события WinEvent нужны,
/// какого размера миниатюра. Без Win32 — покрыто тестами.
/// </summary>
internal static class PipWindow
{
    // Заголовки PiP: Chrome/Edge/Яндекс — «Picture in picture» / «Картинка в картинке», Firefox — «Picture-in-Picture».
    private static readonly string[] Titles =
    {
        "picture in picture", "picture-in-picture", "картинка в картинке",
    };

    /// <summary>Классы окон браузеров: Chromium (Chrome, Edge, Яндекс, Opera) и Firefox.</summary>
    internal static bool IsBrowserClass(string? cls) =>
        cls != null && (cls.StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal) || cls == "MozillaWindowClass"
            || cls == "MozillaDialogClass"); // PiP Firefox живёт в диалоговом окне

    /// <summary>Окно PiP: класс браузера и заголовок ровно «Picture in picture» (регистр не важен).
    /// Точное сравнение, не «содержит»: вкладка с таким словом в названии PiP не считается.</summary>
    public static bool IsPip(string? cls, string? title)
    {
        if (!IsBrowserClass(cls) || title == null) return false;
        var t = title.Trim();
        foreach (var x in Titles)
            if (t.Equals(x, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Флаги SetWindowPos для ЧУЖОГО окна: только сдвиг (NOSIZE|NOZORDER|NOACTIVATE) и ASYNCWINDOWPOS (0x4000) —
    /// запрос уходит в очередь потока окна, а не ждёт его синхронно: окно без цикла сообщений не повесит UI пилюли (TV-116).</summary>
    internal const uint ForeignMoveFlags = 0x0001 | 0x0004 | 0x0010 | 0x4000;

    /// <summary>Окно PiP усыновляем, только если его процесс — браузер (путь exe от ядра). Не узнали путь — не усыновляем.</summary>
    internal static bool IsPipOwner(string? exePath) => BrowserList.IsBrowser(exePath);

    /// <summary>lParam для WM_MOUSEMOVE по центру клиентской области PiP; step качает точку на пиксель, чтобы движение
    /// не склеивалось в «то же место». LOWORD=x, HIWORD=y. Мусорные размеры — (1,1).</summary>
    internal static IntPtr HoverLParam(int w, int h, int step)
    {
        int x = Math.Clamp(w / 2 + (step % 2), 1, 32000), y = Math.Clamp(h / 2, 1, 32000);
        return (IntPtr)((y << 16) | x);
    }

    internal const int OBJID_WINDOW = 0;
    internal const int CHILDID_SELF = 0;

    /// <summary>Событие касается самого окна, а не его части, курсора или каретки.</summary>
    public static bool IsWindowEvent(IntPtr hwnd, int idObject, int idChild) =>
        hwnd != IntPtr.Zero && idObject == OBJID_WINDOW && idChild == CHILDID_SELF;

    /// <summary>Размер миниатюры: ширина = ширине пилюли, высота по соотношению сторон источника, не выше maxHeight.
    /// Мусорные размеры (0, отрицательные, гигантские) → (0,0), миниатюру не показываем.</summary>
    public static (int W, int H) FitWidth(int srcW, int srcH, int width, int maxHeight)
    {
        const int Max = 16384;
        if (srcW <= 0 || srcH <= 0 || srcW > Max || srcH > Max || width <= 0 || maxHeight <= 0) return (0, 0);
        double h = (double)width * srcH / srcW;
        if (h <= maxHeight) return (width, Math.Max(1, (int)Math.Round(h)));
        // Слишком высокое (вертикальное видео): ужимаем по высоте, ширину сохраняем пропорциональной
        int w = Math.Max(1, (int)Math.Round((double)maxHeight * srcW / srcH));
        return (w, maxHeight);
    }

    // ---- спрятать настоящее PiP-окно, оставив его живым для DWM-миниатюры ----
    // Замер на живом Chrome: уход окна за экран оставляет миниатюру живой и звук идёт; SW_HIDE делает миниатюру пустой,
    // DWMWA_CLOAK для чужого окна отклоняется (0x80070005), minimize/alpha=0 хуже.
    internal const int ParkCoord = -32000;

    /// <summary>Окно стоит там, куда мы его уводили (или куда уводит сам Windows свёрнутые окна).</summary>
    public static bool IsParked(int left, int top) => left <= -30000 && top <= -30000;

    /// <summary>Куда вернуть окно: прежнее место, если оно ещё на экране; иначе правый нижний угол рабочей области.
    /// Нужно, когда монитор отключили, пока окно было спрятано, или пилюля упала и окно нашли уже за экраном.</summary>
    public static (int X, int Y) RestorePoint((int X, int Y)? saved, int w, int h, int workL, int workT, int workR, int workB)
    {
        const int Margin = 16, MinVisible = 40;
        if (saved is { } s
            && s.X + w > workL + MinVisible && s.X < workR - MinVisible
            && s.Y + h > workT + MinVisible && s.Y < workB - MinVisible)
            return s;
        return (Math.Max(workL, workR - w - Margin), Math.Max(workT, workB - h - Margin));
    }

    /// <summary>Кнопка «Вернуться на вкладку» в UI Automation PiP: Chrome/Edge — ClassName OverlayWindowBackToTabButton,
    /// Firefox — AutomationId unpip (замер на живых окнах).</summary>
    public static bool IsBackToTabButton(string? className, string? automationId = null) =>
        className == "OverlayWindowBackToTabButton" || automationId == "unpip";
}
