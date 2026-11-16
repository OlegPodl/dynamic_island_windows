using DynamicIsland.Services;

namespace DynamicIsland.Core;

/// <summary>
/// Когда пилюля что-то показывает и анимирует. Вынесено из окна, чтобы правила проверялись тестами:
/// кадры анимации — главный расход CPU пилюли, а индикатор Claude не должен теряться ни в одном виде.
/// </summary>
public static class AnimationPolicy
{
    /// <summary>Нижняя точка мигания кружка Claude: ниже 0.35 он теряется рядом с эквалайзером и бегущей строкой.</summary>
    public const double ClaudeBlinkMinOpacity = 0.35;

    /// <summary>Кружок Claude виден в любом виде пилюли (свёрнутая, плеер, часы), если есть хоть одна сессия.</summary>
    public static bool ClaudeDotVisible(ClaudeState state) => state != ClaudeState.None;

    /// <summary>Мигает только «работает», только в видимом слое и не во сне (экран погас, блокировка, скрыта).</summary>
    public static bool ClaudeDotBlinks(ClaudeState state, bool layerVisible, bool dormant) =>
        state == ClaudeState.Working && layerVisible && !dormant;

    /// <summary>
    /// Бегущая строка крутится постоянно, пока виден свёрнутый плеер (решение владельца, TV-21).
    /// Во сне стоит; остановка всегда возвращает строку в начало, после пробуждения она стартует заново.
    /// </summary>
    public static bool MarqueeRuns(bool mediaLayerVisible, bool dormant) => mediaLayerVisible && !dormant;

    /// <summary>Сдвиг строки после остановки: всегда начало, а не место, где застала пауза.</summary>
    public const double MarqueeStoppedOffset = 0;
}
