using System;
using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,     // значения совпадают с MOD_* у RegisterHotKey
    Ctrl = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>
/// Глобальное сочетание клавиш: модификаторы + одна клавиша (виртуальный код Windows).
/// Строковый вид для settings.json: "Win+Alt+I", "Ctrl+Shift+F9".
/// </summary>
public sealed record HotkeyGesture(HotkeyModifiers Modifiers, int VirtualKey)
{
    /// <summary>По умолчанию: Win+Alt+I («Island»). Windows его не занимает, обычные приложения Win-сочетания почти не используют.</summary>
    public static readonly HotkeyGesture Default = new(HotkeyModifiers.Win | HotkeyModifiers.Alt, 'I');

    public const string DefaultText = "Win+Alt+I";

    /// <summary>«Текст с экрана»: Win+Alt+O («OCR»). Win+Shift+T и Win+Alt+T заняты (замер RegisterHotKey, ошибка 1409).</summary>
    public static readonly HotkeyGesture ScreenTextDefault = new(HotkeyModifiers.Win | HotkeyModifiers.Alt, 'O');

    public const string ScreenTextDefaultText = "Win+Alt+O";

    /// <summary>«Микрофон вкл/выкл»: Win+Alt+U. Win+Alt+M занято Game Bar (запись микрофона).</summary>
    public static readonly HotkeyGesture MicMuteDefault = new(HotkeyModifiers.Win | HotkeyModifiers.Alt, 'U');

    public const string MicMuteDefaultText = "Win+Alt+U";

    /// <summary>«Пуск»-поиск пилюли: Win+Alt+S (замер RegisterHotKey: свободно; Win+Alt+F/W/Tab и Ctrl+Alt+Space заняты, ошибка 1409).</summary>
    public static readonly HotkeyGesture StartDefault = new(HotkeyModifiers.Win | HotkeyModifiers.Alt, 'S');

    public const string StartDefaultText = "Win+Alt+S";

    /// <summary>Переключатель окон: Win+Alt+A (замер RegisterHotKey: свободно; Win+Alt+W/F/Tab заняты).</summary>
    public static readonly HotkeyGesture SwitcherDefault = new(HotkeyModifiers.Win | HotkeyModifiers.Alt, 'A');

    public const string SwitcherDefaultText = "Win+Alt+A";

    /// <summary>Плеер без хаба: предлагаемые сочетания. По умолчанию выключены (стрелки на Win11 заняты Windows, пробел — PowerToys) — пользователь назначает сам.</summary>
    public static readonly HotkeyGesture PlayPauseDefault = new(HotkeyModifiers.Win | HotkeyModifiers.Alt, 0x20);
    public static readonly HotkeyGesture NextTrackDefault = new(HotkeyModifiers.Win | HotkeyModifiers.Alt, 0x27);
    public static readonly HotkeyGesture PrevTrackDefault = new(HotkeyModifiers.Win | HotkeyModifiers.Alt, 0x25);

    private static readonly (HotkeyModifiers Mod, string Name)[] ModOrder =
    {
        (HotkeyModifiers.Ctrl, "Ctrl"), (HotkeyModifiers.Win, "Win"), (HotkeyModifiers.Alt, "Alt"), (HotkeyModifiers.Shift, "Shift"),
    };

    private static readonly Dictionary<int, string> KeyNames = BuildKeyNames();
    private static readonly Dictionary<string, int> KeyCodes =
        KeyNames.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.OrdinalIgnoreCase);

    private static Dictionary<int, string> BuildKeyNames()
    {
        var d = new Dictionary<int, string>();
        for (char c = 'A'; c <= 'Z'; c++) d[c] = c.ToString();
        for (char c = '0'; c <= '9'; c++) d[c] = c.ToString();
        for (int i = 1; i <= 24; i++) d[0x70 + i - 1] = "F" + i;
        d[0x20] = "Space";
        d[0x21] = "PageUp";
        d[0x22] = "PageDown";
        d[0x23] = "End";
        d[0x24] = "Home";
        d[0x25] = "Left";
        d[0x26] = "Up";
        d[0x27] = "Right";
        d[0x28] = "Down";
        d[0x2D] = "Insert";
        d[0x2E] = "Delete";
        d[0xC0] = "`";
        d[0xBD] = "-";
        d[0xBB] = "=";
        d[0xDB] = "[";
        d[0xDD] = "]";
        d[0xBA] = ";";
        d[0xDE] = "'";
        d[0xBC] = ",";
        d[0xBE] = ".";
        d[0xBF] = "/";
        d[0xDC] = "\\";
        return d;
    }

    /// <summary>Клавишу можно назначить (есть в таблице имён).</summary>
    public static bool IsSupportedKey(int virtualKey) => KeyNames.ContainsKey(virtualKey);

    /// <summary>
    /// Годится как глобальное сочетание: известная клавиша и хотя бы Ctrl, Alt или Win.
    /// Один Shift не годится — он перехватил бы обычный ввод заглавных букв.
    /// </summary>
    public bool IsValid =>
        IsSupportedKey(VirtualKey)
        && (Modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0;

    public override string ToString()
    {
        var parts = ModOrder.Where(m => Modifiers.HasFlag(m.Mod)).Select(m => m.Name).ToList();
        parts.Add(KeyNames.TryGetValue(VirtualKey, out var name) ? name : $"0x{VirtualKey:X2}");
        return string.Join("+", parts);
    }

    /// <summary>
    /// Разбирает "Ctrl+Alt+I" (регистр и пробелы не важны, «Control»/«Windows» тоже понимаем).
    /// null — пусто, непонятно или сочетание не годится как глобальное.
    /// </summary>
    public static HotkeyGesture? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        // «Ctrl++» — клавиша «+» не поддерживается; пустая часть означает ошибку
        if (parts.Length < 2 || parts.Any(p => p.Length == 0)) return null;

        var mods = HotkeyModifiers.None;
        foreach (var p in parts[..^1])
        {
            var m = p.ToLowerInvariant() switch
            {
                "ctrl" or "control" => HotkeyModifiers.Ctrl,
                "alt" => HotkeyModifiers.Alt,
                "shift" => HotkeyModifiers.Shift,
                "win" or "windows" => HotkeyModifiers.Win,
                _ => HotkeyModifiers.None,
            };
            if (m == HotkeyModifiers.None || mods.HasFlag(m)) return null; // неизвестный или повтор
            mods |= m;
        }

        if (!KeyCodes.TryGetValue(parts[^1], out int vk)) return null;
        var g = new HotkeyGesture(mods, vk);
        return g.IsValid ? g : null;
    }
}
