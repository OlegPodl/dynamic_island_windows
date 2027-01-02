using System;

namespace DynamicIsland.Core;

/// <summary>Источник уровня звука плеера (TV-166); реализует backend через IAudioMeterInformation. Пока заглушка: уровня нет.</summary>
public interface IAudioLevelSource
{
    /// <summary>Пик 0..1; отрицательное — уровня нет (нет сессии/пауза).</summary>
    double Level { get; }
}

public sealed class NoAudioLevel : IAudioLevelSource
{
    public double Level => -1;
}

/// <summary>Анимации музыки (TV-166): когда они работают и во что превращается уровень звука. Всё под одним выключателем.</summary>
public static class MusicAnim
{
    public const int CoverBlurPixels = 16;      // обложка сжимается до 16 px по длинной стороне и растягивается — размытие без BlurEffect, один раз на трек
    public const double BreathScale = 1.03;     // «дыхание» обложки 1.00 ↔ 1.03
    public const int BreathPeriodMs = 3000;
    public const int BreathFps = 6;
    public const int BreathRunSeconds = 6;      // дышит только первые секунды после открытия хаба, дальше замирает (замер TV-166: вечное дыхание давало ×2,2 CPU при открытом хабе)
    public const int CoverFadeMs = 250;
    public const double BgDim = 0.55;           // затемнение размытой обложки под текст

    /// <summary>Дыхание — только пока играет музыка, виден плеер хаба, окно не спит, анимации разрешены и включён выключатель.</summary>
    public static bool ShouldBreathe(bool enabled, bool playing, bool hubPlayerVisible, bool dormant, bool motionInstant) =>
        enabled && playing && hubPlayerVisible && !dormant && !motionInstant;

    /// <summary>Фон плитки плеера — размытая обложка, если выключатель включён и обложка есть.</summary>
    public static bool ShowCoverBackground(bool enabled, bool hasCover) => enabled && hasCover;

    /// <summary>Размер сжатой обложки: длинная сторона = <see cref="CoverBlurPixels"/>, не меньше 1; нулевые размеры — 1x1.</summary>
    public static (int W, int H) BlurSize(int w, int h)
    {
        if (w <= 0 || h <= 0) return (1, 1);
        double k = (double)CoverBlurPixels / Math.Max(w, h);
        return (Math.Max(1, (int)Math.Round(w * k)), Math.Max(1, (int)Math.Round(h * k)));
    }

    /// <summary>Шаг квантования высоты полоски: перерисовка окна (дорогая, layered) только когда видимо изменилась хоть одна полоска.</summary>
    public const double EqStep = 0.08;

    public static double[] QuantizeBars(double[] bars)
    {
        var r = new double[bars.Length];
        for (int i = 0; i < bars.Length; i++) r[i] = Math.Round(bars[i] / EqStep) * EqStep;
        return r;
    }

    public static bool SameBars(double[]? a, double[] b)
    {
        if (a == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > 1e-9) return false;
        return true;
    }

    /// <summary>
    /// Высоты 4 полосок эквалайзера (0.2..1) по уровню звука; у каждой свой вес, чтобы не двигались строем.
    /// Уровня нет (отрицательный, NaN) — null: остаётся прежняя анимация без уровня.
    /// </summary>
    public static double[]? EqBars(double level)
    {
        var r = new double[4];
        return EqBarsInto(level, r) ? r : null;
    }

    private static readonly double[] BarWeights = { 0.55, 1.0, 0.7, 0.9 };

    /// <summary>Задержка полоски i относительно звука в тиках (10 Гц): полоски двигаются волной, а не строем (TV-174).</summary>
    public const int EqHistory = 4;

    /// <summary>
    /// Высоты полосок из истории уровня: полоска i берёт уровень i тиков назад (hist[0] — свежий). hist[0] &lt; 0 или NaN — уровня нет, false.
    /// Без аллокаций.
    /// </summary>
    public static bool EqBarsFromHistory(double[] hist, double[] dst)
    {
        if (double.IsNaN(hist[0]) || hist[0] < 0) return false;
        for (int i = 0; i < 4; i++)
        {
            double l = Math.Min(1, Math.Max(0, hist[Math.Min(i, hist.Length - 1)]));
            dst[i] = 0.2 + 0.8 * Math.Min(1, l * BarWeights[i]);
        }
        return true;
    }

    /// <summary>Сдвиг истории на тик: старое уходит вглубь, свежий уровень в hist[0].</summary>
    public static void PushLevel(double[] hist, double level)
    {
        for (int i = hist.Length - 1; i > 0; i--) hist[i] = hist[i - 1];
        hist[0] = level;
    }

    /// <summary>То же, что <see cref="EqBars"/>, но в готовый массив из 4 элементов — без аллокаций в тике 10 Гц. false — уровня нет.</summary>
    public static bool EqBarsInto(double level, double[] dst)
    {
        if (double.IsNaN(level) || level < 0) return false;
        double l = Math.Min(1, level);
        for (int i = 0; i < 4; i++) dst[i] = 0.2 + 0.8 * Math.Min(1, l * BarWeights[i]);
        return true;
    }

    /// <summary>Квантование на месте (без нового массива).</summary>
    public static void QuantizeInPlace(double[] bars)
    {
        for (int i = 0; i < bars.Length; i++) bars[i] = Math.Round(bars[i] / EqStep) * EqStep;
    }

    // Тишина/пауза: уровень ниже порога EqQuietTicks тиков подряд — опрашиваем реже; звук вернулся — снова 10 Гц
    public const double EqQuietLevel = 0.05;
    public const int EqQuietTicks = 20;
    public const int EqActiveMs = 100, EqIdleMs = 500;

    public static int EqIntervalMs(int quietTicks) => quietTicks >= EqQuietTicks ? EqIdleMs : EqActiveMs;

}

/// <summary>
/// Нормировка уровня звука для эквалайзера: пик плеера тихий (у Яндекс Музыки ~0,06 при полной громкости), поэтому
/// следим за недавним максимумом (медленно «стекает») и берём корень — тихая музыка тоже двигает полоски.
/// </summary>
public sealed class LevelNorm
{
    public const double Floor = 0.005;  // ниже — тишина, не раздуваем шум (было 0.02 — тихие места музыки считались тишиной, полоски замирали)
    public const double Decay = 0.995;  // за тик (10 Гц) максимум остывает ~за 20 с
    public const double Exponent = 0.7; // было корень (0.5): типичный уровень 0.1–0.5 от пика давал 0.3–0.7, полоски почти не двигались
    private double _peak = Floor;

    public double Next(double raw)
    {
        if (double.IsNaN(raw) || raw < 0) return -1;
        _peak = Math.Max(Math.Max(raw, _peak * Decay), Floor);
        if (raw < Floor) return 0;
        double x = Math.Pow(Math.Min(1, raw / _peak), Exponent);
        // TV-182: у сжатой (громкой, «в полку») музыки x держится у 0.7–1, полоски упираются в потолок и выглядят статично.
        // Растягиваем отклонение от медленного среднего (~2 с): ровный звук не меняется, колебания вокруг среднего видны втрое-вчетверо ярче.
        if (_mean < 0) _mean = x;
        double y = Math.Min(1, Math.Max(MinLevel, x + Gain * (x - _mean)));
        _mean += MeanAlpha * (x - _mean);
        return y;
    }

    public const double Gain = 2.5, MeanAlpha = 0.05, MinLevel = 0.02;
    private double _mean = -1;

    public void Reset() { _peak = Floor; _mean = -1; }
}
