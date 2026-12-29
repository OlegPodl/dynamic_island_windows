namespace DynamicIsland.Core;

/// <summary>Что делает наведение на пилюлю, пока она показывает уведомление.</summary>
public static class HoverPolicy
{
    /// <summary>
    /// Обычное уведомление при наведении уступает место хабу (оно остаётся в плитке «Уведомления»).
    /// Код подтверждения с кнопкой «Копировать» и всплывашки громкости/яркости остаются как были.
    /// </summary>
    public static bool OpenHubOverNotification(bool showingNotification, bool otpActive, bool hudActive)
        => showingNotification && !otpActive && !hudActive;

    /// <summary>TV-165: пока пилюля раскрыта (хаб, плеер, экраны), очередное уведомление не показываем — оно ждёт в очереди до сворачивания.</summary>
    public static bool CanShowQueued(bool expanded) => !expanded;

    /// <summary>
    /// TV-165: уведомление ждёт ухода курсора только если курсор реально над пилюлей. Окно сжалось под неподвижной мышью —
    /// MouseLeave не приходит до первого движения, пилюля «залипала»; проверяем положение курсора, а не флаг.
    /// </summary>
    public static bool WaitForLeave(bool hoveredFlag, bool cursorOverPill) => hoveredFlag && cursorOverPill;

    /// <summary>
    /// TV-164: флаг «курсор над пилюлей» застарел — окно сжалось под неподвижной мышью, MouseLeave не пришёл.
    /// Застрявший флаг блокирует HUD громкости (он показывается только поверх свёрнутой без наведения). Не трогаем, пока миниатюра PiP держит хаб.
    /// </summary>
    public static bool IsStaleHover(bool hoveredFlag, bool cursorOverPill, bool pipHolds) => hoveredFlag && !cursorOverPill && !pipHolds;
}
