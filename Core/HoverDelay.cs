using System;

namespace DynamicIsland.Core;

/// <summary>Задержка перед разворачиванием пилюли по наведению (TV-59): пределы, шаг ползунка, решение «разворачивать ли».</summary>
public static class HoverDelay
{
    public const int MinMs = 0, MaxMs = 3000, DefaultMs = 1000, StepMs = 100;

    /// <summary>Миллисекунды в пределах 0..3000 (мусор из settings.json прижимается к границам).</summary>
    public static int Clamp(int ms) => Math.Clamp(ms, MinMs, MaxMs);

    /// <summary>0 — разворачивать сразу, как раньше.</summary>
    public static bool IsImmediate(int ms) => Clamp(ms) == 0;

    /// <summary>Разворачиваем по окончании ожидания, только если курсор всё ещё над пилюлей и она свёрнута.</summary>
    public static bool ShouldExpand(bool cursorOverPill, bool stillCompact) => cursorOverPill && stillCompact;

    public static string Format(int ms)
    {
        ms = Clamp(ms);
        return ms == 0 ? "сразу" : $"{ms / 1000.0:0.0} с";
    }
}
