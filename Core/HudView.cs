namespace DynamicIsland.Core;

/// <summary>Тексты и заполнение полосы HUD (TV-39ui). Чистые функции — покрыто тестами.</summary>
public static class HudView
{
    public static string Title(HudKind k) => k switch
    {
        HudKind.Microphone => "Микрофон",
        HudKind.Brightness => "Яркость",
        _ => "Громкость",
    };

    public static string Body(HudEvent e) => e.Muted ? "Без звука" : e.Percent + "%";

    /// <summary>Доля заполнения полосы 0..1; «без звука» — пусто.</summary>
    public static double Fill(HudEvent e) => e.Muted ? 0 : System.Math.Clamp(e.Percent, 0, 100) / 100.0;

    /// <summary>TV-44ui: клик по пилюле переключает mute только на HUD громкости (не микрофон/яркость).</summary>
    public static bool ClickTogglesMute(HudKind k) => k == HudKind.Volume;

    /// <summary>Сколько держим HUD после последнего события.</summary>
    public static readonly System.TimeSpan Duration = System.TimeSpan.FromMilliseconds(1500);
}
