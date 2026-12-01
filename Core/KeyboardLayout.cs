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

/// <summary>Замер раскладки (TV-78): HKL окна ввода и окно на переднем плане (0 — неизвестно).</summary>
public readonly record struct LayoutSample(long Hkl, long Window);

/// <summary>
/// Последняя увиденная раскладка: первое значение — точка отсчёта (без события), дальше — только смены языка в том же окне.
/// TV-78: в Windows раскладка своя у каждого окна, поэтому Alt+Tab в окно с другим языком — не смена: новое окно молча
/// становится отсчётом. Исключение — возврат в прежнее окно после короткого чужого (всплывашка Win+Space, переключатель):
/// если язык этого окна стал другим, чем был в нём, — это смена, пользователь переключил её там.
/// </summary>
public sealed class LayoutTracker
{
    /// <summary>Сколько может прожить «чужое» окно между двумя замерами одного окна, чтобы считаться всплывашкой.</summary>
    public static readonly TimeSpan TransientWindow = TimeSpan.FromSeconds(2);

    private int? _last;
    private long _win, _prevWin;
    private int _prevLang;
    private long _winSinceMs;

    /// <summary>Замер без окна (окно неизвестно — считаем тем же). hkl 0 — пропуск. true — язык сменился.</summary>
    public bool OnSample(long hkl, out LayoutChange change) => OnSample(new LayoutSample(hkl, 0), 0, out change);

    /// <summary>hkl 0 (окна в фокусе нет / не удалось) — пропуск. nowMs — монотонные часы. true — язык сменился в окне ввода.</summary>
    public bool OnSample(LayoutSample s, long nowMs, out LayoutChange change)
    {
        change = default;
        if (s.Hkl == 0) return false;
        int lang = KeyboardLayouts.LangId(s.Hkl);
        if (_last == null) { _last = lang; _win = s.Window; _winSinceMs = nowMs; return false; }

        bool changed;
        if (s.Window == _win)
            changed = _last != lang;
        else
        {
            // Окно сменилось: обычно это Alt+Tab — новое окно становится отсчётом без HUD.
            bool backFromTransient = s.Window == _prevWin && nowMs - _winSinceMs <= (long)TransientWindow.TotalMilliseconds;
            changed = backFromTransient && _prevLang != lang;
            _prevWin = _win; _prevLang = _last.Value;
            _win = s.Window; _winSinceMs = nowMs;
        }
        _last = lang;
        if (changed) change = KeyboardLayouts.Describe(lang);
        return changed;
    }

    /// <summary>Забыть точку отсчёта (после выключения следующий замер снова станет отсчётом, без HUD).</summary>
    public void Reset() { _last = null; _win = _prevWin = 0; _prevLang = 0; }
}
