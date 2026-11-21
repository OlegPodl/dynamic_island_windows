namespace DynamicIsland.Core;

/// <summary>Подписи плиток хаба (TV-52). Чистые функции — покрыты тестами.</summary>
public static class HubView
{
    /// <summary>«пусто», «1 запись», «3 записи», «5 записей», «11 записей», «21 запись».</summary>
    public static string RecordsText(int n)
    {
        if (n <= 0) return "пусто";
        int last = n % 10, lastTwo = n % 100;
        string word = lastTwo is >= 11 and <= 14 ? "записей"
            : last == 1 ? "запись"
            : last is >= 2 and <= 4 ? "записи"
            : "записей";
        return $"{n} {word}";
    }
}
