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

    private static readonly double[] BarWeights = { 0.8, 1.0, 0.65, 0.9 };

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
    public const double Floor = 0.02;   // ниже — тишина, не раздуваем шум
    public const double Decay = 0.995;  // за тик (10 Гц) максимум остывает ~за 20 с
    private double _peak = Floor;

    public double Next(double raw)
    {
        if (double.IsNaN(raw) || raw < 0) return -1;
        _peak = Math.Max(Math.Max(raw, _peak * Decay), Floor);
        if (raw < Floor) return 0;
        return Math.Sqrt(Math.Min(1, raw / _peak));
    }

    public void Reset() => _peak = Floor;
}
