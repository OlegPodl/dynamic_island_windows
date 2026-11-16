using System;

namespace DynamicIsland.Core;

/// <summary>Разбор позиции трека от чужого плеера: данные недоверенные, проверяем до UI и до перемотки.</summary>
public static class TimelineGuard
{
    public static readonly TimeSpan MaxTrack = TimeSpan.FromHours(24);
    public static readonly TimeSpan Slack = TimeSpan.FromHours(1);

    /// <summary>null — длина неизвестна или бессмысленна (End &lt;= Start, отрицательная позиция до начала не пугает: UI зажмёт).</summary>
    public static TrackProgress? Build(TimeSpan start, TimeSpan end, TimeSpan position, DateTimeOffset updatedAt, bool isPlaying, bool canSeek)
    {
        if (end <= start) return null;
        // Плеер недоверенный: нелепые числа дали бы OverflowException в TimeSpan-арифметике UI на каждом кадре
        if (start < TimeSpan.Zero || end > MaxTrack) return null;
        if (position < start - Slack || position > end + Slack) return null;
        return new TrackProgress(start, end, position, updatedAt, isPlaying, canSeek);
    }

    /// <summary>Можно ли перематывать на target: источник разрешает и цель внутри Start..End.</summary>
    public static bool IsSeekAllowed(TrackProgress? p, TimeSpan target) =>
        p is { CanSeek: true } && p.HasDuration && target >= p.Start && target <= p.End;
}
