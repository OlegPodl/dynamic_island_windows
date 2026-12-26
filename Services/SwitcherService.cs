using System.Collections.Generic;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// Ядро переключателя окон (Alt+Tab-подобного, без перехвата системных клавиш — по своему сочетанию). Интерфейс для экрана:
///  • <see cref="Snapshot"/> — окна сверху вниз по Z-порядку (первое — текущее; <see cref="WindowSwitch.InitialIndex"/> — с чего начать выбор);
///  • <see cref="Activate"/> — вывести окно вперёд (свёрнутое разворачивается; ожидание и «толчки» идут в фоне, UI не блокируется); false — окно уже закрыто или это стало другое окно;
///  • <see cref="Close"/> — попросить окно закрыться (WM_CLOSE);
///  • <see cref="WindowSwitch.Move"/> — шаг выбора по кругу.
/// Превью окна — DWM thumbnail (PipThumbnail.Register(хост, (nint)window.Handle)); Elevated — окно с правами администратора:
/// переключиться на него можно, закрыть и двигать его Windows не даст.
/// Постоянных потоков, таймеров и хуков нет: список строится по запросу (EnumWindows, единицы миллисекунд).
/// </summary>
public sealed class SwitcherService
{
    public IReadOnlyList<SwitchWindow> Snapshot() => WindowList.Snapshot();
    public bool Activate(SwitchWindow w) => WindowList.Activate(w);
    public bool Close(SwitchWindow w) => WindowList.Close(w);
}
