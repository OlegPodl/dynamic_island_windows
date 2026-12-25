namespace DynamicIsland.Core;

/// <summary>Приветствие в шапке хаба по часу суток; в шапке хаба.</summary>
public static class Greeting
{
    public static string For(int hour) => hour switch
    {
        >= 5 and < 12 => "Доброе утро",
        >= 12 and < 18 => "Добрый день",
        >= 18 and < 23 => "Добрый вечер",
        _ => "Доброй ночи",
    };
}
