namespace DynamicIsland.Core;

/// <summary>Что показывает главный экран раскрытой пилюли (TV-33): плеер или часы/дата/лимит.</summary>
internal static class MainScreen
{
    /// <summary>Плеер — если есть медиа и пользователь не ушёл на главный экран кнопкой «домой».
    /// Без медиа выбор не важен: показываем часы.</summary>
    public static bool ShowPlayer(bool hasMedia, bool homeChosen) => hasMedia && !homeChosen;

    /// <summary>Лишняя ширина под кнопку перехода между плеером и главным экраном.</summary>
    public const double SwitchButtonExtraWidth = 40;
}
