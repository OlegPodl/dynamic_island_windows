using System;

namespace DynamicIsland.Core;

/// <summary>Что показывает системный HUD в пилюле (TV-39).</summary>
public enum HudKind { Volume, Microphone, Brightness, CapsLock, NumLock }

/// <summary>Одно изменение: уровень 0..100 и «без звука» (для яркости всегда false).</summary>
public readonly record struct HudEvent(HudKind Kind, int Percent, bool Muted);

/// <summary>
/// Чистая логика HUD: перевод долей в проценты, значок, отсев повторов.
/// Win32 здесь нет — покрыто тестами. Потокобезопасно: уведомления громкости приходят из потока COM.
/// </summary>
public sealed class HudFilter
{
    private readonly object _gate = new();
    private readonly int[] _percent = { -1, -1, -1, -1, -1 };
    private readonly bool[] _muted = new bool[5];

    /// <summary>Доля 0..1 (или мусор: NaN, отрицательное, больше 1) → процент 0..100.</summary>
    public static int ToPercent(float scalar)
    {
        if (float.IsNaN(scalar) || scalar <= 0) return 0;
        if (scalar >= 1) return 100;
        return (int)Math.Round(scalar * 100.0);
    }

    /// <summary>Запомнить уровень без показа HUD: при подключении к устройству и при смене устройства по умолчанию.
    /// Иначе включение наушников с другой громкостью вызвало бы HUD, которого пользователь не просил.</summary>
    public void Baseline(HudKind kind, int percent, bool muted)
    {
        lock (_gate) { _percent[(int)kind] = Math.Clamp(percent, 0, 100); _muted[(int)kind] = muted; }
    }

    /// <summary>Как Accept, но первое значение для этого вида запоминается молча: Windows присылает начальное значение
    /// сразу при регистрации (яркость), а это не действие пользователя. false на первом вызове.</summary>
    public bool AcceptAfterBaseline(HudKind kind, int percent, bool muted, out HudEvent ev)
    {
        percent = Math.Clamp(percent, 0, 100);
        lock (_gate)
        {
            if (_percent[(int)kind] < 0)
            {
                _percent[(int)kind] = percent; _muted[(int)kind] = muted;
                ev = new HudEvent(kind, percent, muted);
                return false;
            }
        }
        return Accept(kind, percent, muted, out ev);
    }

    /// <summary>Нужно ли показать HUD: уровень или «без звука» изменились с прошлого раза.</summary>
    public bool Accept(HudKind kind, int percent, bool muted, out HudEvent ev)
    {
        percent = Math.Clamp(percent, 0, 100);
        ev = new HudEvent(kind, percent, muted);
        lock (_gate)
        {
            int i = (int)kind;
            if (_percent[i] == percent && _muted[i] == muted) return false;
            _percent[i] = percent; _muted[i] = muted;
            return true;
        }
    }

    /// <summary>Значок Segoe Fluent Icons для HUD.</summary>
    public static string Glyph(HudEvent e) => e.Kind switch
    {
        HudKind.Brightness => "\uE706",
        HudKind.CapsLock or HudKind.NumLock => "\uE765", // \u043A\u043B\u0430\u0432\u0438\u0430\u0442\u0443\u0440\u0430
        HudKind.Microphone => e.Muted || e.Percent == 0 ? "\uF781" : "\uE720",
        _ => e.Muted || e.Percent == 0 ? "\uE74F"
            : e.Percent < 34 ? "\uE992" : e.Percent < 67 ? "\uE993" : "\uE995",
    };
}
