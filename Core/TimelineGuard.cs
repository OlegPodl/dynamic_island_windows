using System;

namespace DynamicIsland.Core;

/// <summary>Разбор позиции трека от чужого плеера: данные недоверенные, проверяем до UI и до перемотки.</summary>
public static class TimelineGuard
{
    /// <summary>null — длина неизвестна или бессмысленна (End &lt;= Start, отрицательная позиция до начала не пугает: UI зажмёт).</summary>
    public static TrackProgress? Build(TimeSpan start, TimeSpan end, TimeSpan position, DateTimeOffset updatedAt, bool isPlaying, bool canSeek)
    {
        if (end <= start) return null;
        return new TrackProgress(start, end, position, updatedAt, isPlaying, canSeek);
    }

    /// <summary>Можно ли перематывать на target: источник разрешает и цель внутри Start..End.</summary>
    public static bool IsSeekAllowed(TrackProgress? p, TimeSpan target) =>
        p is { CanSeek: true } && p.HasDuration && target >= p.Start && target <= p.End;
}
