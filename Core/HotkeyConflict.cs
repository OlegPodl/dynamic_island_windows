namespace DynamicIsland.Core;

/// <summary>Какие действия можно повесить на глобальное сочетание.</summary>
public enum HotkeySlot
{
    /// <summary>Скрыть или показать пилюлю.</summary>
    Toggle,
    /// <summary>Текст с экрана.</summary>
    Text,
    /// <summary>Микрофон вкл/выкл.</summary>
    Mic,
    /// <summary>Пауза/плей плеера.</summary>
    PlayPause,
    /// <summary>Следующий трек.</summary>
    NextTrack,
    /// <summary>Предыдущий трек.</summary>
    PrevTrack,
    /// <summary>«Пуск»-поиск.</summary>
    Start,
    /// <summary>Переключатель окон.</summary>
    Switcher,
}

/// <summary>Одно сочетание на два действия не назначить: Windows отдала бы его только первому.</summary>
public static class HotkeyConflict
{
    private static readonly HotkeySlot[] All = (HotkeySlot[])System.Enum.GetValues(typeof(HotkeySlot));

    public static string Name(HotkeySlot slot) => slot switch
    {
        HotkeySlot.Toggle => "Скрыть или показать пилюлю",
        HotkeySlot.Text => "Текст с экрана",
        HotkeySlot.Mic => "Микрофон вкл/выкл",
        HotkeySlot.PlayPause => "Плеер: пауза/плей",
        HotkeySlot.NextTrack => "Плеер: следующий трек",
        HotkeySlot.Start => "Поиск приложений и файлов",
        HotkeySlot.Switcher => "Переключатель окон",
        _ => "Плеер: предыдущий трек",
    };

    /// <summary>Название другого действия с таким же сочетанием; null — свободно. saved — сохранённый текст сочетания каждого действия.</summary>
    public static string? Find(HotkeySlot slot, HotkeyGesture gesture, System.Func<HotkeySlot, string?> saved)
    {
        foreach (var other in All)
        {
            if (other == slot) continue;
            if (HotkeyGesture.Parse(saved(other)) == gesture) return Name(other);
        }
        return null;
    }

    /// <summary>Прежний вид для трёх действий (остальные считаются свободными).</summary>
    public static string? Find(HotkeySlot slot, HotkeyGesture gesture, string? toggle, string? text, string? mic) =>
        Find(slot, gesture, s => s switch { HotkeySlot.Toggle => toggle, HotkeySlot.Text => text, HotkeySlot.Mic => mic, _ => null });
}
