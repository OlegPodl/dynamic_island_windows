namespace DynamicIsland.Core;

/// <summary>
/// Страницы хаба: 0 — главная (плеер, часы, буфер, монитор, Claude), 1 — инструменты.
/// Листание стрелками внизу хаба; при сворачивании пилюли — снова главная.
/// </summary>
public sealed class HubPager
{
    public const int Count = 2;

    public int Page { get; private set; }

    public bool CanPrev => Page > 0;
    public bool CanNext => Page < Count - 1;

    /// <summary>Вперёд; false — уже последняя, ничего не изменилось.</summary>
    public bool Next()
    {
        if (!CanNext) return false;
        Page++;
        return true;
    }

    /// <summary>Назад; false — уже первая, ничего не изменилось.</summary>
    public bool Prev()
    {
        if (!CanPrev) return false;
        Page--;
        return true;
    }

    public void Reset() => Page = 0;
}
