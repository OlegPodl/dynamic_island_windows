using System;

namespace DynamicIsland.Core;

/// <summary>
/// Когда сбрасывать рабочий набор процесса. Пилюля почти всё время спит, а ~120 МБ её рабочего набора — страницы .NET/WPF,
/// которые после старта больше не нужны. Сброс подкачивает нужное обратно по требованию, поэтому делаем его редко:
/// один раз после старта, потом не чаще раза в 15 минут и только когда пилюля свёрнута.
/// </summary>
public static class MemoryTrim
{
    public static readonly TimeSpan AfterStart = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(15);

    /// <summary>Пилюля была развёрнута и сброс пропущен — повторяем проверку через <see cref="Retry"/>, а не через <see cref="Every"/>.</summary>
    public static readonly TimeSpan Retry = TimeSpan.FromSeconds(30);

    /// <summary>Через сколько проверять снова: после сброса — <see cref="Every"/>, после пропуска — <see cref="Retry"/>.</summary>
    public static TimeSpan NextCheck(bool trimmedNow) => trimmedNow ? Every : Retry;

    /// <summary>Через сколько после закрытия хаба сбрасывать рабочий набор и как часто это допустимо (TV-166: хаб раздувает рабочий набор, ждать 15 минут незачем).</summary>
    public static readonly TimeSpan AfterHub = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan HubMinGap = TimeSpan.FromMinutes(5);

    /// <summary>true — после закрытия хаба пора сбросить: пилюля свёрнута и с прошлого сброса прошло <see cref="HubMinGap"/>.</summary>
    public static bool DueAfterHub(DateTime? lastTrimUtc, DateTime nowUtc, bool pillExpanded) =>
        !pillExpanded && (lastTrimUtc is null || nowUtc - lastTrimUtc.Value >= HubMinGap);

    /// <summary>true — пора сбросить: прошло <see cref="Every"/> с прошлого сброса (или сброса ещё не было) и пилюля свёрнута.</summary>
    public static bool Due(DateTime? lastTrimUtc, DateTime nowUtc, bool pillExpanded)
    {
        if (pillExpanded) return false;
        return lastTrimUtc is null || nowUtc - lastTrimUtc.Value >= Every;
    }
}
