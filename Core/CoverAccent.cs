using System;

namespace DynamicIsland.Core;

/// <summary>Цвет пилюли от обложки (TV-25): фон-тон и яркий акцент для эквалайзера и полосы прогресса.</summary>
public readonly record struct CoverAccent(byte BgR, byte BgG, byte BgB, byte HiR, byte HiG, byte HiB)
{
    /// <summary>Сторона уменьшенной копии обложки: 16×16 хватает для среднего цвета, считается один раз на смену обложки.</summary>
    public const int SampleSize = 16;

    /// <summary>Яркость фона: достаточно тёмная, чтобы белый текст читался (контраст ≥ 7:1 при любом оттенке).</summary>
    public const double BackgroundLightness = 0.22;
    public const double HighlightLightness = 0.68;

    /// <summary>
    /// Считает акцент по пикселям BGRA (как отдаёт WPF Bgra32). Почти серые, чёрные и белые пиксели не в счёт:
    /// их вклад — вес насыщенности. Нет заметного цвета (серая обложка) — null, пилюля остаётся чёрной.
    /// </summary>
    public static CoverAccent? Compute(ReadOnlySpan<byte> bgra)
    {
        // Доминирующий оттенок, а не среднее: синий фон с оранжевым пятном в среднем дал бы серый
        const int Bins = 12;
        Span<double> bw = stackalloc double[Bins], br_ = stackalloc double[Bins], bg_ = stackalloc double[Bins], bb_ = stackalloc double[Bins];
        double wsum = 0;
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            if (bgra[i + 3] < 128) continue; // прозрачные пиксели
            int b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
            int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            if (max < 40 || min > 225) continue;
            double sat = (max - min) / (double)max;
            double w = sat * sat * (max / 255.0);
            int bin = Math.Min(Bins - 1, (int)(ToHsl(r / 255.0, g / 255.0, b / 255.0).H * Bins));
            bw[bin] += w; br_[bin] += r * w; bg_[bin] += g * w; bb_[bin] += b * w; wsum += w;
        }
        if (wsum < 0.5) return null; // меньше, чем у пары по-настоящему цветных пикселей

        int best = 0;
        for (int k = 1; k < Bins; k++) if (bw[k] > bw[best]) best = k;
        var (h, s, _) = ToHsl(br_[best] / bw[best] / 255, bg_[best] / bw[best] / 255, bb_[best] / bw[best] / 255);
        if (s < 0.12) return null;
        var (br, bg, bb) = FromHsl(h, Math.Min(s, 0.6), BackgroundLightness);
        var bgLum = Luminance(br, bg, bb);
        // Синий и фиолетовый при той же светлоте тусклее по восприятию: поднимаем светлоту акцента до контраста 4.5:1 с фоном
        byte hr = 0, hg = 0, hb = 0;
        for (double l = HighlightLightness; l <= 0.95; l += 0.02)
        {
            (hr, hg, hb) = FromHsl(h, Math.Min(Math.Max(s, 0.45), 0.9), l);
            if (Contrast(Luminance(hr, hg, hb), bgLum) >= 4.5) break;
        }
        return new CoverAccent(br, bg, bb, hr, hg, hb);
    }

    /// <summary>Относительная яркость sRGB (WCAG) — для проверки читаемости.</summary>
    public static double Luminance(byte r, byte g, byte b)
    {
        static double Lin(byte c) { var v = c / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
    }

    public static double Contrast(double l1, double l2) => (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);

    internal static (double H, double S, double L) ToHsl(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
        if (d < 1e-9) return (0, 0, l);
        double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h / 6, s, l);
    }

    internal static (byte R, byte G, byte B) FromHsl(double h, double s, double l)
    {
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
        static double Hue(double p, double q, double t)
        {
            if (t < 0) t += 1; if (t > 1) t -= 1;
            return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
        }
        byte C(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return (C(Hue(p, q, h + 1.0 / 3)), C(Hue(p, q, h)), C(Hue(p, q, h - 1.0 / 3)));
    }
}
