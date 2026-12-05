namespace DynamicIsland.Core;

/// <summary>Чистые правила интерфейса «текст с экрана» (TV-85): рамка выделения и подтверждение в пилюле.</summary>
public static class ScreenTextView
{
    /// <summary>Рамка меньше этой стороны (физические пиксели) — случайный клик, а не выделение.</summary>
    public const int MinSide = 8;

    /// <summary>Прямоугольник из двух углов в любом порядке; null — слишком мал.</summary>
    public static (int X, int Y, int Width, int Height)? Area(double x1, double y1, double x2, double y2)
    {
        int left = (int)System.Math.Round(System.Math.Min(x1, x2)), top = (int)System.Math.Round(System.Math.Min(y1, y2));
        int w = (int)System.Math.Round(System.Math.Max(x1, x2)) - left, h = (int)System.Math.Round(System.Math.Max(y1, y2)) - top;
        return w < MinSide || h < MinSide ? null : (left, top, w, h);
    }

    /// <summary>
    /// Подтверждение в пилюле. Самого распознанного текста здесь нет намеренно: заголовок уходит в журнал.
    /// copied — удалось ли положить текст в буфер (смотрим только при Ok).
    /// </summary>
    public static (string Title, string Body) Toast(ScreenTextStatus status, bool copied) => status switch
    {
        ScreenTextStatus.Ok when copied => ("Текст скопирован", "Вставьте: Ctrl+V"),
        ScreenTextStatus.Ok => ("Не удалось скопировать", "Буфер обмена занят"),
        ScreenTextStatus.NoText => ("Текст не найден", "Выделите область с текстом"),
        ScreenTextStatus.NoLanguage => ("Нет языка распознавания", "Добавьте его в параметрах Windows"),
        _ => ("Не удалось распознать", "Попробуйте ещё раз"),
    };
}
