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

    /// <summary>Подпись пункта меню трея.</summary>
    public string MenuText => Hidden ? "Показать пилюлю" : "Скрыть пилюлю";
}
