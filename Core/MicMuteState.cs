using System;

namespace DynamicIsland.Core;

/// <summary>
/// Состояние «без звука» микрофона по умолчанию. null — устройства нет (индикатор прячем).
/// Событие только при реальном изменении: повтор того же значения и смена устройства
/// с тем же состоянием индикатор не дёргают.
/// </summary>
public sealed class MicMuteState
{
    /// <summary>true — микрофон выключен, false — включён, null — устройства записи нет.</summary>
    public bool? IsMuted { get; private set; }

    /// <summary>Состояние изменилось (новое значение).</summary>
    public event Action<bool?>? Changed;

    /// <summary>Принять новое состояние; true — оно отличалось.</summary>
    public bool Update(bool? muted)
    {
        if (IsMuted == muted) return false;
        IsMuted = muted;
        Changed?.Invoke(muted);
        return true;
    }
}
