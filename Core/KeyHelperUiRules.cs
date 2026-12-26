namespace DynamicIsland.Core;

/// <summary>Тексты и состояния строки «Перехват в окнах администратора» (TV-148ui). Чистые функции — покрыты тестом.</summary>
public static class KeyHelperUiRules
{
    public const string Title = "Перехват в окнах администратора";
    public const string Subtitle = "Без помощника поверх окон с правами администратора действуют обычные Win и Alt+Tab.";
    public const string Hint = KeyHelperSetupRules.TrustNote;

    public static string StatusText(HelperStatus s) => s switch
    {
        HelperStatus.Running => "Работает",
        HelperStatus.InstalledNotRunning => "Установлен, не запущен",
        _ => "Не установлен",
    };

    /// <summary>Помощник работает: зелёная точка; иначе — нейтральная.</summary>
    public static bool IsActive(HelperStatus s) => s == HelperStatus.Running;

    public static string ButtonText(HelperStatus s) => s == HelperStatus.NotInstalled ? "Включить" : "Отключить";

    /// <summary>Нужна ли сейчас заметка «в админ-окнах не работает» (когда помощник работает — нет).</summary>
    public static bool ShowUipiNote(HelperStatus s) => s != HelperStatus.Running;

    /// <summary>Сообщение под кнопкой после действия; пусто — ничего не показывать.</summary>
    public static string ResultMessage(SetupResult r, bool install) => r switch
    {
        SetupResult.Ok => "",
        SetupResult.Cancelled => "Вы отменили запрос Windows — ничего не изменилось.",
        SetupResult.NoHelperFile => "Не найден файл помощника рядом с приложением. Переустановите приложение.",
        SetupResult.DifferentAccount => "Запрос подтверждён под другой учётной записью. Подтвердите под своей.",
        _ => install ? "Не удалось включить помощника." : "Не удалось отключить помощника.",
    };
}
