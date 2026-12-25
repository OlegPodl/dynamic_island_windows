namespace DynamicIsland.Core;

/// <summary>
/// Кнопка с подтверждением удержанием: мышью срабатывает только по завершении удержания, а обычный клик (отпускание)
/// ничего не делает. Клавиатура и автоматизация (UI Automation Invoke) приходят как Click без нажатия мышью и срабатывают сразу,
/// чтобы кнопка оставалась доступной.
/// </summary>
public sealed class HoldGuard
{
    private bool _byMouse;

    public void MouseDown() => _byMouse = true;

    /// <summary>Мышь ушла с кнопки без отпускания на ней: Click не будет, флаг не должен остаться.</summary>
    public void Reset() => _byMouse = false;

    /// <summary>Обработка Click: true — выполнить действие сейчас (не от мыши).</summary>
    public bool ClickShouldCommit()
    {
        bool viaMouse = _byMouse;
        _byMouse = false;
        return !viaMouse;
    }
}
