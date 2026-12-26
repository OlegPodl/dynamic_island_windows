using System;

namespace DynamicIsland.Core;

/// <summary>Геометрия ленты-карусели переключателя окон (TV-143): какие окна видны вокруг выбранного и какого размера рамки. Без UI — проверяется тестами.</summary>
public static class SwitcherStrip
{
    /// <summary>Сколько соседей с каждой стороны: на узком экране один.</summary>
    public static int Radius(double workAreaWidth) => workAreaWidth >= 960 ? 2 : 1;

    /// <summary>Диапазон видимых индексов вокруг выбранного: окно сдвигается к краю списка, чтобы лента не пустела, если окон хватает.</summary>
    public static (int First, int Last) Visible(int selected, int count, int radius)
    {
        if (count <= 0) return (0, -1);
        int span = Math.Min(count, radius * 2 + 1);
        int first = Math.Clamp(selected - radius, 0, count - span);
        return (first, first + span - 1);
    }

    /// <summary>Размер рамки миниатюры по расстоянию от выбранного: 0 — крупная, дальше — меньше.</summary>
    public static (double W, double H) Box(int distance) => Math.Abs(distance) switch
    {
        0 => (240, 140),
        1 => (150, 88),
        _ => (104, 60),
    };

    /// <summary>Ширина окна под ленту радиуса r: рамки + промежутки + поля.</summary>
    public static double WindowWidth(int radius)
    {
        double sum = Box(0).W;
        for (int d = 1; d <= radius; d++) sum += 2 * Box(d).W;
        return sum + radius * 2 * Gap + 2 * Pad;
    }

    public const double Gap = 14, Pad = 24;

    /// <summary>Подпись «3 из 7».</summary>
    public static string Counter(int selected, int count) => $"{selected + 1} из {count}";
}
