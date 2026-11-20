namespace DynamicIsland.Core;

/// <summary>
/// Caps/Num Lock (TV-46): чистая логика без Win32. Raw Input шлёт и нажатие, и отпускание, и автоповтор зажатой клавиши;
/// HUD нужен один раз на нажатие. Состояние переключается нашей моделью (стартовое берём у Windows, потом сверяем).
/// Хранится только «вкл/выкл» двух клавиш — какие именно клавиши печатает пользователь, мы не запоминаем.
/// </summary>
public sealed class LockKeyTracker
{
    public const int VkCapital = 0x14, VkNumLock = 0x90;

    private readonly object _gate = new();
    private bool _capsOn, _numOn, _capsDown, _numDown;

    /// <summary>Запомнить состояние молча (старт, сверка с Windows).</summary>
    public void Sync(bool capsOn, bool numOn)
    {
        lock (_gate) { _capsOn = capsOn; _numOn = numOn; }
    }

    /// <summary>Разбор клавиши. true — показать HUD (ev заполнен). Чужие клавиши — false без запоминания.</summary>
    public bool OnKey(int vk, bool isBreak, out HudEvent ev)
    {
        ev = default;
        if (vk != VkCapital && vk != VkNumLock) return false;
        lock (_gate)
        {
            if (vk == VkCapital)
            {
                if (isBreak) { _capsDown = false; return false; }
                if (_capsDown) return false;   // автоповтор зажатой клавиши
                _capsDown = true; _capsOn = !_capsOn;
                ev = new HudEvent(HudKind.CapsLock, _capsOn ? 100 : 0, false);
                return true;
            }
            if (isBreak) { _numDown = false; return false; }
            if (_numDown) return false;
            _numDown = true; _numOn = !_numOn;
            ev = new HudEvent(HudKind.NumLock, _numOn ? 100 : 0, false);
            return true;
        }
    }
}
