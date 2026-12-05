using System;

namespace DynamicIsland.Interop;

/// <summary>
/// Режим ввода (TV-82) спрашиваем у системы только при смене окна или фокуса, а не на каждом замере 4 раза в секунду:
/// трекеру он нужен лишь в этот момент. Переключение настройки подхватится со следующей сменой окна.
/// </summary>
internal sealed class InputModeCache
{
    private readonly Func<bool> _read;
    private readonly object _gate = new();
    private (IntPtr Window, IntPtr Focus)? _at;
    private bool _value;

    public InputModeCache(Func<bool> read) => _read = read;

    public bool Get(IntPtr window, IntPtr focus)
    {
        lock (_gate)
        {
            if (_at != (window, focus)) { _value = _read(); _at = (window, focus); }
            return _value;
        }
    }
}
