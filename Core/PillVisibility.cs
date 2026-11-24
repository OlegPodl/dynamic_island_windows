using System;

namespace DynamicIsland.Core;

/// <summary>
/// Скрыта ли пилюля по горячей клавише или из трея. Скрытая пилюля не видна, не анимируется
/// и не показывает уведомления — они ждут в очереди и покажутся после возврата (как «не беспокоить»).
/// </summary>
public sealed class PillVisibility
{
    public bool Hidden { get; private set; }

    /// <summary>Срабатывает только при настоящей смене состояния.</summary>
    public event Action<bool>? Changed;

    public void Toggle() => Set(!Hidden);

    public void Set(bool hidden)
    {
        if (hidden == Hidden) return;
        Hidden = hidden;
        Changed?.Invoke(hidden);
    }

    /// <summary>
    /// Спрятано ли окно пилюли: вручную (Alt+I/трей) — всегда; из-за полноэкранного приложения — кроме момента показа уведомления.
    /// </summary>
    public static bool WindowHidden(bool userHidden, bool autoHidden, bool notifying) =>
        userHidden || (autoHidden && !notifying);

    /// <summary>Подпись пункта меню трея.</summary>
    public string MenuText => Hidden ? "Показать пилюлю" : "Скрыть пилюлю";
}
