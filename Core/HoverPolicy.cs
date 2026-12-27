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
}
