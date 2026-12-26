using System;

namespace DynamicIsland.Core;

/// <summary>Какое радио переключаем.</summary>
public enum RadioKind { WiFi, Bluetooth }

/// <summary>Итог запроса доступа к радио (без типов WinRT, чтобы ядро тестировалось).</summary>
public enum RadioAccessResult { Allowed, Denied }

/// <summary>Состояние одного радио: есть ли оно, можно ли им управлять, включено ли.</summary>
public readonly record struct RadioState(bool Present, bool Available, bool On)
{
    /// <summary>Радио нет вовсе или политика/пользователь запретили управление.</summary>
    public static readonly RadioState None = new(false, false, false);
}

/// <summary>
/// Состояние тумблеров Wi-Fi и Bluetooth. Только данные: опроса и таймеров нет,
/// сервис присылает новые значения по событию StateChanged и при открытии хаба.
/// Событие — только при реальном изменении.
/// </summary>
public sealed class RadioToggles
{
    private RadioState _wifi = RadioState.None;
    private RadioState _bt = RadioState.None;

    public RadioState Get(RadioKind kind) => kind == RadioKind.WiFi ? _wifi : _bt;

    /// <summary>Тумблер можно показывать и нажимать.</summary>
    public bool CanToggle(RadioKind kind) { var s = Get(kind); return s.Present && s.Available; }

    /// <summary>Что получится после нажатия: null — нажимать нельзя.</summary>
    public bool? TargetOn(RadioKind kind) => CanToggle(kind) ? !Get(kind).On : null;

    public event Action<RadioKind, RadioState>? Changed;

    /// <summary>Принять новое состояние; true — оно отличалось.</summary>
    public bool Update(RadioKind kind, RadioState state)
    {
        // Радио, которым нельзя управлять, не бывает «включённым» с точки зрения UI.
        if (!state.Present || !state.Available) state = state with { On = false };
        if (Get(kind) == state) return false;
        if (kind == RadioKind.WiFi) _wifi = state; else _bt = state;
        Changed?.Invoke(kind, state);
        return true;
    }

    /// <summary>Сопоставить ответ RequestAccessAsync: разрешено — управляем, иначе «недоступно».</summary>
    public static RadioState FromAccess(RadioAccessResult access, bool on) =>
        new(true, access == RadioAccessResult.Allowed, access == RadioAccessResult.Allowed && on);
}
