using System;
using System.Globalization;

namespace DynamicIsland.Core;

/// <summary>Смена раскладки (TV-65): «RU» / «Русский», LANGID из HKL.</summary>
public readonly record struct LayoutChange(int LangId, string Short, string Name);

/// <summary>Чистые правила раскладки (TV-65). Покрыто тестами.</summary>
public static class KeyboardLayouts
{
    /// <summary>Как часто сверяем раскладку окна в фокусе, пока HUD включён.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>Язык ввода — младшие 16 бит HKL.</summary>
    public static int LangId(long hkl) => (int)(hkl & 0xFFFF);

    /// <summary>
    /// TV-82: строка журнала на каждый HUD раскладки — язык до и после (LANGID), класс окна, процесс, класс фокуса.
    /// Без заголовков и текста окон. Имена задаёт чужое приложение: управляющие символы убираем, длину режем.
    /// </summary>
    public static string LogLine(int fromLang, int toLang, string? windowClass, LayoutOrigin origin) =>
        string.Create(CultureInfo.InvariantCulture,
            $"layout: hud {fromLang:X4} -> {toLang:X4} cls={Clean(windowClass, "?")} proc={Clean(origin.Process, "?")} focus={Clean(origin.FocusClass, "none")}");

    private static string Clean(string? s, string empty)
    {
        if (string.IsNullOrEmpty(s)) return empty;
        var chars = s.Length > 80 ? s.AsSpan(0, 80).ToArray() : s.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (char.IsControl(chars[i]) || chars[i] is '\u2028' or '\u2029') chars[i] = '?';
        return new string(chars);
    }

    /// <summary>«RU»/«Русский» по LANGID; неизвестный — «0409» и пустое имя не бывает (шестнадцатеричный код).</summary>
    public static LayoutChange Describe(int langId)
    {
        try
        {
            var c = CultureInfo.GetCultureInfo(langId);
            var shortName = c.TwoLetterISOLanguageName.ToUpperInvariant();
            var name = c.Parent is { } p && !string.IsNullOrEmpty(p.Name) ? p.NativeName : c.NativeName;
            if (name.Length > 0) name = char.ToUpper(name[0], c) + name[1..];
            if (shortName.Length == 2) return new LayoutChange(langId, shortName, name);
        }
        catch (CultureNotFoundException) { }
        catch (ArgumentException) { }
        var hex = langId.ToString("X4", CultureInfo.InvariantCulture);
        return new LayoutChange(langId, hex, hex);
    }
}

/// <summary>
/// Замер раскладки: HKL окна ввода и класс окна переднего плана (null — неизвестно). Процесс окна и окно с фокусом
/// (0 — фокуса нет, раскладка взята у окна переднего плана) нужны только строке журнала (TV-82).
/// </summary>
public readonly record struct LayoutSample(long Hkl, string? WindowClass, uint ProcessId = 0, IntPtr FocusWindow = default, IntPtr Window = default,
    bool PerWindowInput = false);

/// <summary>Откуда замер (TV-82): имя процесса окна переднего плана и класс окна с фокусом (null — нет или неизвестно).</summary>
public readonly record struct LayoutOrigin(string? Process, string? FocusClass);

/// <summary>
/// Последняя увиденная раскладка: первое значение — точка отсчёта (без события), дальше — только смены языка.
/// Правило владельца (TV-78): HUD — только если язык реально сменился, в том числе при переходе в окно с другой раскладкой.
/// Окна оболочки, в которые не печатают (рабочий стол, панель задач, переключатель Alt+Tab), пропускаем: их поток
/// держит свою, давно устаревшую раскладку (замер: Progman — EN при RU у всех окон), и проход через них на Alt+Tab/Win+D
/// давал ложный HUD «EN», а следом «RU».
/// TV-82: в режиме одного языка на все приложения поток неактивного окна держит старую раскладку, и система досинхронизирует
/// его лишь после активации (замер: Firefox EN, пока не активирован, при RU у активного; владелец: HUD на Telegram → Firefox ложный).
/// Там смена окна сама язык не меняет: всё, что <see cref="SettleAfterSwitch"/> после смены окна (или окна с фокусом), не судим,
/// а первый замер после выдержки молча становится отсчётом. Режим «своя раскладка у окна» — правило владельца как есть, сразу.
/// </summary>
public sealed class LayoutTracker
{
    private static readonly string[] ShellClasses =
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "ForegroundStaging",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "TaskSwitcherWnd",
    };

    /// <summary>Сколько после смены окна система досинхронизирует поток и язык не судим (TV-82, режим одного языка).</summary>
    public static readonly TimeSpan SettleAfterSwitch = TimeSpan.FromMilliseconds(400);

    private int? _last;
    private (IntPtr Window, IntPtr Focus) _at;
    private long? _switchedAt;

    /// <summary>LANGID точки отсчёта (null — замеров ещё не было): «язык до» для журнала.</summary>
    public int? LastLang => _last;

    /// <summary>Окно оболочки без ввода — его раскладке не верим.</summary>
    public static bool IsShellWindow(string? cls) => cls != null && Array.IndexOf(ShellClasses, cls) >= 0;

    /// <summary>Замер без окна. hkl 0 — пропуск. true — язык сменился.</summary>
    public bool OnSample(long hkl, out LayoutChange change) => OnSample(new LayoutSample(hkl, null), 0, out change);

    /// <summary>hkl 0 (окна в фокусе нет) или окно оболочки — пропуск, отсчёт не трогаем. true — язык сменился.</summary>
    /// <param name="nowMs">Монотонные миллисекунды замера.</param>
    public bool OnSample(LayoutSample s, long nowMs, out LayoutChange change)
    {
        change = default;
        // Проход через оболочку не трогает и окно: возврат в то же окно — не переход, смена языка там (Win+Space) видна сразу.
        if (s.Hkl == 0 || IsShellWindow(s.WindowClass)) return false;
        int lang = KeyboardLayouts.LangId(s.Hkl);
        var at = (s.Window, s.FocusWindow);
        if (at != _at) { _at = at; _switchedAt = s.PerWindowInput ? null : nowMs; }
        if (_last == null) { _last = lang; _switchedAt = null; return false; }
        if (_switchedAt is long since)
        {
            if (nowMs - since < (long)SettleAfterSwitch.TotalMilliseconds) return false;
            _switchedAt = null;
            _last = lang; // новый отсчёт после досинхронизации — без HUD
            return false;
        }
        if (_last == lang) return false;
        _last = lang;
        change = KeyboardLayouts.Describe(lang);
        return true;
    }

    /// <summary>Забыть точку отсчёта (после выключения следующий замер снова станет отсчётом, без HUD).</summary>
    public void Reset() => _last = null;
}
