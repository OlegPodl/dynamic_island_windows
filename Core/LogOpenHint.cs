namespace DynamicIsland.Core;

/// <summary>Подпись под кнопкой «Открыть журнал»: обычная или короткая подсказка, если открыть не удалось.</summary>
public static class LogOpenHint
{
    public const string Normal = "Файл журнала работы — пригодится, если что-то пошло не так";
    public const string Failed = "Не удалось открыть: для .txt нет программы по умолчанию. Файл: log.txt в папке данных приложения";

    public static string Text(bool opened) => opened ? Normal : Failed;
}
