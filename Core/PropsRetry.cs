using System.Collections.Generic;

namespace DynamicIsland.Core;

/// <summary>
/// Однократный повтор чтения свойств трека: чужой плеер (Яндекс Музыка) в первые секунды после старта/смены трека
/// объявляет сеанс раньше, чем заполнит свойства, и первое чтение бросает. Повторяем один раз на сеанс, пока свойства
/// не прочитаются; успешное чтение сбрасывает метку (следующий сбой снова получит один повтор).
/// </summary>
internal sealed class PropsRetry
{
    /// <summary>Через сколько повторить чтение.</summary>
    internal static readonly System.TimeSpan Delay = System.TimeSpan.FromMilliseconds(1500);

    private readonly HashSet<string> _claimed = new();

    /// <summary>true — это первый сбой подряд у сеанса: повторить один раз. Повторный сбой — false (не зацикливаемся).</summary>
    internal bool TryClaim(string sessionKey)
    {
        lock (_claimed) return _claimed.Add(sessionKey);
    }

    /// <summary>Свойства прочитались (или сеанс закрылся): метку сбросить.</summary>
    internal void Clear(string sessionKey)
    {
        lock (_claimed) _claimed.Remove(sessionKey);
    }
}
