using System;

namespace DynamicIsland.Core;

/// <summary>
/// Чистая логика миниатюры окна видео (TV-30): какое окно считать PiP, какие события WinEvent нужны,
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
}
