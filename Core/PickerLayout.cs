namespace DynamicIsland.Core;

/// <summary>TV-68ui: где рисовать образец с HEX рядом с курсором (чистая функция — покрыта тестами).</summary>
public static class PickerLayout
{
    /// <summary>Отступ образца от курсора: GetPixel читает точку под курсором, образец туда попадать не должен.</summary>
    public const double Offset = 24;

    /// <summary>
    /// Левый верхний угол образца: справа-снизу от курсора; у правого/нижнего края — с другой стороны.
    /// Образец никогда не накрывает сам курсор.
    /// </summary>
    public static (double X, double Y) LabelAt(double cursorX, double cursorY, double labelW, double labelH, double areaW, double areaH)
    {
        double x = cursorX + Offset + labelW <= areaW ? cursorX + Offset : cursorX - Offset - labelW;
        double y = cursorY + Offset + labelH <= areaH ? cursorY + Offset : cursorY - Offset - labelH;
        return (x, y);
    }
}
