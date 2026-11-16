using System;

namespace DynamicIsland.Core;

/// <summary>
/// Позиция в треке для полосы прогресса (TV-24). Чистая математика без ввода-вывода: система отдаёт позицию
/// редко (при смене состояния), между событиями её дорисовываем по часам — таймера в сервисе нет.
/// </summary>
public sealed record TrackProgress(TimeSpan Start, TimeSpan End, TimeSpan Position, DateTimeOffset UpdatedAt, bool IsPlaying, bool CanSeek)
{
    /// <summary>Сколько после перемотки держим показанную цель, пока не придёт снимок с новой позицией.</summary>
    public static readonly TimeSpan SeekHold = TimeSpan.FromSeconds(3);

    public static readonly TrackProgress None = new(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.MinValue, false, false);

    public TimeSpan Duration => End > Start ? End - Start : TimeSpan.Zero;

    /// <summary>Полоса показывается, только если длина известна (у прямых эфиров её нет).</summary>
    public bool HasDuration => Duration > TimeSpan.Zero;

    /// <summary>Позиция «сейчас»: пока играет — прибавляем время с последнего обновления; всегда внутри трека.</summary>
    public TimeSpan PositionAt(DateTimeOffset now)
    {
        var pos = Position;
        if (IsPlaying && now > UpdatedAt) pos += now - UpdatedAt;
        if (pos < Start) pos = Start;
        if (pos > End) pos = End;
        return pos - Start;
    }

    /// <summary>Доля пройденного, 0..1.</summary>
    public double FractionAt(DateTimeOffset now) =>
        HasDuration ? Math.Clamp(PositionAt(now).TotalSeconds / Duration.TotalSeconds, 0, 1) : 0;

    /// <summary>Доля для показа: в первые <see cref="SeekHold"/> после перемотки — цель + ход часов, дальше — по снимку.</summary>
    public double DisplayFraction(DateTimeOffset now, TimeSpan? seekTarget, DateTimeOffset seekAt)
    {
        if (seekTarget is { } t && HasDuration && now >= seekAt && now - seekAt < SeekHold)
        {
            var pos = t + (IsPlaying ? now - seekAt : TimeSpan.Zero);
            return Math.Clamp(pos.TotalSeconds / Duration.TotalSeconds, 0, 1);
        }
        return FractionAt(now);
    }

    /// <summary>Куда перематывать при клике/перетаскивании на доле fraction (абсолютная позиция по часам трека).</summary>
    public TimeSpan SeekTarget(double fraction) =>
        Start + TimeSpan.FromSeconds(Duration.TotalSeconds * Math.Clamp(double.IsNaN(fraction) ? 0 : fraction, 0, 1));

    /// <summary>Полоса двигается сама только пока трек играет, плеер раскрыт и виден, пилюля не спит.</summary>
    public static bool ShouldTick(bool isPlaying, bool playerVisible, bool dormant) => isPlaying && playerVisible && !dormant;

    /// <summary>«3:07» или «1:02:03».</summary>
    public static string Format(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
}
