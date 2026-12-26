using System.Collections.Generic;

namespace DynamicIsland.Core;

/// <summary>Экраны раскрытой пилюли. Main — хаб из плиток, остальные вложены в него.</summary>
public enum IslandScreen
{
    Main,
    Player,
    Commands,
    Monitor,
    MediaList,
    NotifList,
    AudioList,
    ClipList,
    Shelf,
    ScreenTime,
}

/// <summary>
/// Стек экранов раскрытой пилюли: «Назад» возвращает на предыдущий экран, пока не дойдёт до главного.
/// Главный экран лежит на дне всегда и в стек не кладётся.
/// </summary>
public sealed class ScreenStack
{
    private readonly List<IslandScreen> _stack = new();

    public IslandScreen Current => _stack.Count == 0 ? IslandScreen.Main : _stack[^1];

    /// <summary>Есть куда возвращаться — показываем кнопку «Назад».</summary>
    public bool CanGoBack => _stack.Count > 0;

    public int Depth => _stack.Count;

    /// <summary>
    /// Открывает экран поверх текущего. Если он уже есть в стеке, возвращаемся к нему
    /// (а не кладём второй раз) — так стек не растёт по кругу. Main сбрасывает стек.
    /// </summary>
    public void Open(IslandScreen screen)
    {
        if (screen == IslandScreen.Main)
        {
            Reset();
            return;
        }
        int i = _stack.IndexOf(screen);
        if (i >= 0)
            _stack.RemoveRange(i + 1, _stack.Count - i - 1);
        else
            _stack.Add(screen);
    }

    /// <summary>Шаг назад. false — уже на главном.</summary>
    public bool Back()
    {
        if (_stack.Count == 0) return false;
        _stack.RemoveAt(_stack.Count - 1);
        return true;
    }

    /// <summary>Экран стал недоступен (например, остался один источник медиа) — убираем его из стека.</summary>
    public void Remove(IslandScreen screen) => _stack.RemoveAll(s => s == screen);

    /// <summary>Пилюля свернулась — в следующий раз раскрываемся на главном.</summary>
    public void Reset() => _stack.Clear();
}
