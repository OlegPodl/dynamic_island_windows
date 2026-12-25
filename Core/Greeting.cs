namespace DynamicIsland.Core;

/// <summary>Приветствие в шапке хаба по часу суток; на плитке часов ему место, только пока нет строк камеры/микрофона.</summary>
public static class Greeting
{
    public static string For(int hour) => hour switch
    {
        >= 5 and < 12 => "Доброе утро",
        >= 12 and < 18 => "Добрый день",
        >= 18 and < 23 => "Добрый вечер",
        _ => "Доброй ночи",
    };

    /// <summary>Плитка 100 px: с приветствием, часами, датой и строкой камеры/микрофона не умещается — уступает приветствие.</summary>
    public static bool Visible(bool camLine, bool micLine) => !camLine && !micLine;
}
