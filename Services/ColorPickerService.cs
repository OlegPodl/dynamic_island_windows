using System;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// Пипетка (TV-68), ядро: снять цвет под курсором и положить HEX в буфер обмена. UI-оверлей (лупа, клик) — frontend.
/// Без фоновой работы: всё по вызову. Вызывать в UI-потоке (буфер обмена открывается с окном пилюли).
/// </summary>
public static class ColorPickerService
{
    /// <summary>Цвет под курсором сейчас (для живого превью в оверлее); null — не вышло.</summary>
    public static PickedColor? Peek() => ScreenPixel.UnderCursor();

    /// <summary>Снять цвет под курсором и скопировать «#RRGGBB». Вернёт цвет или null (не снялся / буфер занят).</summary>
    public static PickedColor? PickToClipboard(IntPtr hwnd) => Pick(ScreenPixel.UnderCursor, hex => ClipboardNative.WriteText(hwnd, hex));

    /// <summary>Логика выбора отдельно от Win32 — для тестов.</summary>
    internal static PickedColor? Pick(Func<PickedColor?> read, Func<string, bool> copy)
    {
        if (read() is not PickedColor c) return null;
        if (copy(c.Hex)) return c;
        Log.Write("colorpick: clipboard busy");
        return null;
    }
}
