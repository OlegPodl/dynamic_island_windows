using System;

namespace DynamicIsland.Core;

/// <summary>Прямоугольник в пикселях.</summary>
internal readonly record struct PxRect(int X, int Y, int W, int H);

/// <summary>
/// Раскладка окна-хоста миниатюры PiP под пилюлей (TV-30ui). Всё в физических пикселях экрана.
/// Без WPF и Win32 — покрыто тестами.
/// </summary>
internal static class PipLayout
{
    /// <summary>Рамка цвета пилюли вокруг видео.</summary>
    public const int InsetDip = 4;
    /// <summary>Зазор между пилюлей и миниатюрой.</summary>
    public const int GapDip = 6;
    /// <summary>Максимальная высота хоста, чтобы вертикальный ролик не уехал на пол-экрана.</summary>
    public const int MaxHeightDip = 360;
    /// <summary>Полоса с двумя кнопками под видео (TV-34ui).</summary>
    public const int StripDip = 30;

    /// <summary>
    /// Хост по ширине пилюли (по центру экрана), сразу под ней. Thumb — прямоугольник видео внутри хоста (клиентские пиксели хоста).
    /// null — миниатюру не показываем (мусорный размер источника или пилюля нулевая).
    /// </summary>
    public static (PxRect Host, PxRect Thumb)? Compute(int srcW, int srcH, int pillW, int pillBottom, int screenW, double dpiScale, int stripDip = 0)
    {
        if (pillW <= 0 || screenW <= 0 || dpiScale <= 0) return null;
        int inset = (int)Math.Round(InsetDip * dpiScale);
        int gap = (int)Math.Round(GapDip * dpiScale);
        int maxH = (int)Math.Round(MaxHeightDip * dpiScale) - 2 * inset;
        int innerW = pillW - 2 * inset;
        var (w, h) = PipWindow.FitWidth(srcW, srcH, innerW, maxH);
        if (w <= 0 || h <= 0) return null;

        int hostW = w + 2 * inset, hostH = h + 2 * inset + (int)Math.Round(Math.Max(0, stripDip) * dpiScale);
        int x = (screenW - hostW) / 2;
        var host = new PxRect(x, pillBottom + gap, hostW, hostH);
        return (host, new PxRect(inset, inset, w, h));
    }

    /// <summary>
    /// Хост строго по прямоугольнику плитки хаба (TV-52): видео вписывается по центру в плитку за вычетом рамки и полосы с кнопками.
    /// Thumb — клиентские пиксели хоста. null — плитка нулевая или источник мусорный.
    /// </summary>
    public static (PxRect Host, PxRect Thumb)? ComputeInRect(int srcW, int srcH, PxRect tile, double dpiScale, int stripDip = 0)
    {
        if (tile.W <= 0 || tile.H <= 0 || srcW <= 0 || srcH <= 0 || dpiScale <= 0) return null;
        int inset = (int)Math.Round(InsetDip * dpiScale);
        int strip = (int)Math.Round(Math.Max(0, stripDip) * dpiScale);
        int availW = tile.W - 2 * inset, availH = tile.H - 2 * inset - strip;
        if (availW <= 0 || availH <= 0) return null;
        double scale = Math.Min((double)availW / srcW, (double)availH / srcH);
        int w = (int)Math.Floor(srcW * scale), h = (int)Math.Floor(srcH * scale);
        if (w <= 0 || h <= 0) return null;
        var thumb = new PxRect(inset + (availW - w) / 2, inset + (availH - h) / 2, w, h);
        return (tile, thumb);
    }

    /// <summary>Шаг затухания: alpha 0..255 за steps шагов, шаг в диапазоне [1..steps].</summary>
    public static byte FadeAlpha(int step, int steps, bool fadeIn)
    {
        if (steps <= 0) return fadeIn ? (byte)255 : (byte)0;
        step = Math.Clamp(step, 0, steps);
        double t = (double)step / steps;
        t = 1 - (1 - t) * (1 - t); // ease-out
        return (byte)Math.Round((fadeIn ? t : 1 - t) * 255);
    }
}
