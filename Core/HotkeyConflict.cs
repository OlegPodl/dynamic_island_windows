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
}

/// <summary>Одно сочетание на два действия не назначить: Windows отдала бы его только первому.</summary>
public static class HotkeyConflict
{
    public static string Name(HotkeySlot slot) => slot switch
    {
        HotkeySlot.Toggle => "Скрыть или показать пилюлю",
        HotkeySlot.Text => "Текст с экрана",
        _ => "Микрофон вкл/выкл",
    };

    /// <summary>Название другого действия с таким же сочетанием; null — свободно.</summary>
    public static string? Find(HotkeySlot slot, HotkeyGesture gesture, string? toggle, string? text, string? mic)
    {
        foreach (var other in new[] { HotkeySlot.Toggle, HotkeySlot.Text, HotkeySlot.Mic })
        {
            if (other == slot) continue;
            var saved = HotkeyGesture.Parse(other switch { HotkeySlot.Toggle => toggle, HotkeySlot.Text => text, _ => mic });
            if (saved == gesture) return Name(other);
        }
        return null;
    }
}
