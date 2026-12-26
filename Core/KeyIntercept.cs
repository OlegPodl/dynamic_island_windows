using System;

namespace DynamicIsland.Core;

/// <summary>Что надо сделать по итогам нажатий (выполняет UI-поток, не колбэк хука).</summary>
public enum InterceptAction { None, OpenStart, OpenSwitcher, SwitcherNext, SwitcherPrev, SwitcherCommit, SwitcherCancel }

/// <summary>Ответ автомата на одну клавишу: съесть ли её, вставить ли «маску» VK 0xE8, какое действие запросить.</summary>
public readonly record struct InterceptResult(bool Swallow, bool InjectMask, InterceptAction Action)
{
    public static readonly InterceptResult Pass = new(false, false, InterceptAction.None);
}

/// <summary>
/// Автомат перехвата одиночного Win (наш Start) и Alt+Tab (наш переключатель). Чистая логика: хук только кормит её кодами клавиш.
/// Код клавиши нигде не сохраняется и не пишется в журнал; хранится лишь, какие из Win/Alt/Ctrl/Shift/Tab зажаты прямо сейчас.
/// Правила:
///  • Win-down всегда пропускаем (иначе ломаются Win+X). Любая другая клавиша, пока Win зажат (или Win нажат при уже зажатых
///    Alt/Ctrl/Shift) — это сочетание, мы его не трогаем. Win-up без помех = одиночный Win: просим Start и просим вставить 0xE8
///    до отпускания (Windows считает это комбинацией и не открывает своё меню «Пуск»); сам Win-up пропускаем — Win не залипнет.
///  • Alt+Tab (без Ctrl и Win): Tab съедаем (и его отпускание), первый открывает переключатель, повторы двигают выбор, Shift — назад;
///    Esc отменяет; отпускание Alt подтверждает. Alt всегда пропускаем, а перед его отпусканием вставляем 0xE8,
///    иначе Windows решила бы, что Alt нажимали одну, и подсветила меню окна.
/// </summary>
public sealed class KeyIntercept
{
    public const int VkTab = 0x09, VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12, VkEscape = 0x1B;
    public const int VkLWin = 0x5B, VkRWin = 0x5C, VkLShift = 0xA0, VkRShift = 0xA1, VkLControl = 0xA2, VkRControl = 0xA3, VkLMenu = 0xA4, VkRMenu = 0xA5;
    public const int VkMask = 0xE8; // не назначенная клавиша
    /// <summary>Дольше этого Win не считается «одиночным нажатием» (человек передумал).</summary>
    public const int WinHoldMs = 800;
    /// <summary>Win «зажат» без новых событий дольше этого — считаем, что отпускание потеряно.</summary>
    public const int StuckMs = 2000;

    private bool _winDown, _winTainted, _altDown, _ctrlDown, _shiftDown, _switcherOpen, _altMask, _tabSwallowed, _escSwallowed;
    private long _winAt, _winLast;

    /// <summary>Что-то зажато или открыт переключатель — пора сверять состояние с реальной клавиатурой.</summary>
    public bool Busy => _winDown || _altDown || _switcherOpen;
    /// <summary>Win или Alt сейчас зажаты: следующее нажатие Win/Alt — первое («свежее»), по нему решаем, перехватывать ли.</summary>
    public bool ModifierHeld => _winDown || _altDown;
    public bool SwitcherOpen => _switcherOpen;

    private static bool IsWin(int vk) => vk is VkLWin or VkRWin;
    private static bool IsAlt(int vk) => vk is VkMenu or VkLMenu or VkRMenu;
    private static bool IsCtrl(int vk) => vk is VkControl or VkLControl or VkRControl;
    private static bool IsShift(int vk) => vk is VkShift or VkLShift or VkRShift;

    /// <param name="altContext">Флаг LLKHF_ALTDOWN из события хука (Alt зажат в момент этой клавиши) — надёжнее GetAsyncKeyState внутри хука;
    /// null — не знаем (тесты, старое поведение). Расхождение с нашим состоянием лечит залипание: потерянное отпускание Alt закрывает переключатель.</param>
    public InterceptResult OnKey(int vk, bool down, bool injected, long tickMs, bool? altContext = null, Func<int, bool>? isDown = null)
    {
        if (injected) return InterceptResult.Pass; // свои 0xE8 и чужие программы не трогаем

        // Любое Win/Alt-down (в т.ч. автоповтор): сверяем ОСТАЛЬНЫЕ клавиши с железом (потерянные отпускания после Win+L, Ctrl+Alt+Del). Саму клавишу события не трогаем:
        // внутри LL-хука её состояние ещё не обновлено.
        var resynced = InterceptAction.None;
        if (down && isDown != null && (IsWin(vk) || IsAlt(vk))) resynced = Resync(isDown, vk);

        if (altContext is { } alt && !IsWin(vk) && !IsAlt(vk) && !IsCtrl(vk) && !IsShift(vk))
        {
            if (_altDown && !alt)
            {
                // Alt-up мы не увидели (смена окна/сессии): забываем Alt и закрываем переключатель без выбора
                _altDown = false; _altMask = false;
                if (_switcherOpen) { _switcherOpen = false; return new InterceptResult(false, false, InterceptAction.SwitcherCancel); }
            }
            else if (!_altDown && alt) _altDown = true; // хук встал при уже зажатом Alt
        }

        if (IsWin(vk))
        {
            if (down)
            {
                if (_winDown && tickMs - _winLast <= StuckMs) { _winLast = tickMs; _winTainted = true; return resynced == InterceptAction.None ? InterceptResult.Pass : new InterceptResult(false, false, resynced); } // автоповтор или вторая Win-клавиша (сброс залипшего Alt с закрытием переключателя не теряем)
                // _winDown залип (Win-up потерян) — начинаем заново
                _winDown = true; _winAt = tickMs; _winLast = tickMs;
                _winTainted = _altDown || _ctrlDown || _shiftDown;
                return resynced == InterceptAction.None ? InterceptResult.Pass : new InterceptResult(false, false, resynced);
            }
            bool single = _winDown && !_winTainted && tickMs - _winAt <= WinHoldMs;
            _winDown = false; _winTainted = false;
            return single ? new InterceptResult(false, true, InterceptAction.OpenStart) : InterceptResult.Pass;
        }

        if (IsAlt(vk))
        {
            if (down) { _altDown = true; _winTainted |= _winDown; return InterceptResult.Pass; } // (Alt при Alt-down сам не сбрасывается: Resync его пропускает)
            _altDown = false;
            bool mask = _altMask; _altMask = false;
            var action = InterceptAction.None;
            if (_switcherOpen) { _switcherOpen = false; action = InterceptAction.SwitcherCommit; }
            return new InterceptResult(false, mask, action);
        }

        if (IsCtrl(vk)) { _ctrlDown = down; if (down) _winTainted |= _winDown; return InterceptResult.Pass; }
        if (IsShift(vk)) { _shiftDown = down; if (down) _winTainted |= _winDown; return InterceptResult.Pass; }

        if (down && _winDown) _winTainted = true; // Win+что угодно — сочетание

        if (vk == VkTab)
        {
            if (!down)
            {
                if (_tabSwallowed) { _tabSwallowed = false; return new InterceptResult(true, false, InterceptAction.None); }
                return InterceptResult.Pass;
            }
            if (!_altDown || _ctrlDown || _winDown) { _tabSwallowed = false; return InterceptResult.Pass; } // Ctrl+Alt+Tab и Win+Tab — системные; потерянный Tab-up не должен съесть отпускание обычного Tab
            _tabSwallowed = true; _altMask = true;
            if (!_switcherOpen) { _switcherOpen = true; return new InterceptResult(true, false, InterceptAction.OpenSwitcher); }
            return new InterceptResult(true, false, _shiftDown ? InterceptAction.SwitcherPrev : InterceptAction.SwitcherNext);
        }

        if (vk == VkEscape)
        {
            if (!down)
            {
                if (_escSwallowed) { _escSwallowed = false; return new InterceptResult(true, false, InterceptAction.None); }
                return InterceptResult.Pass;
            }
            if (!_switcherOpen) { _escSwallowed = false; return InterceptResult.Pass; }
            _switcherOpen = false; _escSwallowed = true;
            return new InterceptResult(true, false, InterceptAction.SwitcherCancel);
        }

        return InterceptResult.Pass;
    }

    /// <summary>
    /// Сверка с реальной клавиатурой (isDown — GetAsyncKeyState): отпускание, которое хук не увидел (блокировка, смена сессии,
    /// высокие права, чужой хук), иначе оставило бы автомат «зажатым». Без таймеров: зовётся на очередной клавише, пока Busy.
    /// Возвращает действие, если из-за сброса надо закрыть переключатель.
    /// </summary>
    public InterceptAction Resync(Func<int, bool> isDown, int eventVk = 0)
    {
        // клавишу самого события (и её пару) не сверяем: её состояние в LL-хуке ещё старое
        bool skipWin = IsWin(eventVk), skipAlt = IsAlt(eventVk);
        if (_winDown && !skipWin && !isDown(VkLWin) && !isDown(VkRWin)) { _winDown = false; _winTainted = false; }
        if (_ctrlDown && !isDown(VkLControl) && !isDown(VkRControl)) _ctrlDown = false;
        if (_shiftDown && !isDown(VkLShift) && !isDown(VkRShift)) _shiftDown = false;
        if (_tabSwallowed && !isDown(VkTab)) _tabSwallowed = false;
        if (_escSwallowed && !isDown(VkEscape)) _escSwallowed = false;
        if (_altDown && !skipAlt && !isDown(VkLMenu) && !isDown(VkRMenu))
        {
            _altDown = false; _altMask = false;
            if (_switcherOpen) { _switcherOpen = false; return InterceptAction.SwitcherCancel; }
        }
        return InterceptAction.None;
    }

    /// <summary>Забыть всё (хук снят, блокировка, выключение). Открытый переключатель просим закрыть без выбора.</summary>
    public InterceptAction Reset()
    {
        bool open = _switcherOpen;
        _winDown = _winTainted = _altDown = _ctrlDown = _shiftDown = _switcherOpen = _altMask = _tabSwallowed = _escSwallowed = false;
        return open ? InterceptAction.SwitcherCancel : InterceptAction.None;
    }
}

/// <summary>Когда перехват работает: чистые правила (проверяются тестами), чтобы хук не мешал в играх и скрытой пилюле.</summary>
public static class KeyInterceptPolicy
{
    /// <summary>Хук вообще нужен: включён выключатель, пилюля показана, нет игровой сессии TV-111. Полноэкранное окно хук снимает сам (поток хука).</summary>
    public static bool WantHook(bool enabled, bool pillHidden, bool gameSession) => enabled && !pillHidden && !gameSession;

    /// <summary>Открывать наше окно по Win/Alt+Tab можно, только если спереди не полноэкранное окно (игра): там действуют обычные Win и Alt+Tab.</summary>
    /// <summary>
    /// Окна «Пуск»/поиска Windows (Medium), которые открываются поверх админ-окна по одиночному Win. Пока спереди такое окно, права проверяем у окна ПОД ним
    /// (последнего «настоящего» переднего): иначе второй Win, закрывающий меню Windows, перехватился бы нами и открыл наш Start поверх админ-окна.
    /// </summary>
    public static bool IsStartHostExe(string? exePath)
    {
        var n = System.IO.Path.GetFileName(exePath ?? "");
        return n.Equals("StartMenuExperienceHost.exe", StringComparison.OrdinalIgnoreCase) || n.Equals("SearchHost.exe", StringComparison.OrdinalIgnoreCase)
            || n.Equals("SearchApp.exe", StringComparison.OrdinalIgnoreCase) || n.Equals("ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <param name="foregroundHigher">Спереди окно с правами выше наших (диспетчер задач): UIPI не пустит нашу «маску» Win, Windows открыл бы свой «Пуск» вместе с нашим —
    /// поэтому там не перехватываем, действуют обычные Win и Alt+Tab.</param>
    public static bool AllowAction(InterceptAction a, bool fullscreenForeground, bool foregroundHigher = false) =>
        !((fullscreenForeground || foregroundHigher) && a is InterceptAction.OpenStart or InterceptAction.OpenSwitcher);
}
