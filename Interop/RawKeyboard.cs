using System;
using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

/// <summary>
/// Raw Input клавиатуры (TV-46) для Caps/Num Lock: окно пилюли получает WM_INPUT (RIDEV_INPUTSINK — и в фоне).
/// Это не хук: чужой ввод не задерживаем и не меняем. Из события читаем только код клавиши и «отпущена ли»;
/// ни символы, ни устройство не сохраняем.
/// </summary>
internal static class RawKeyboard
{
    public const int WM_INPUT = 0x00FF;
    private const uint RIDEV_INPUTSINK = 0x100, RIDEV_REMOVE = 0x1, RID_INPUT = 0x10000003;
    private const uint RIM_TYPEKEYBOARD = 1;
    private const ushort RI_KEY_BREAK = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices([In] RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint command, byte[]? data, ref uint size, uint headerSize);
    [DllImport("user32.dll")]
    private static extern short GetKeyState(int vk);

    /// <summary>sizeof(RAWINPUTHEADER) = DWORD dwType + DWORD dwSize + HANDLE hDevice + WPARAM wParam: 24 на x64, 16 на x86.
    /// GetRawInputData требует ровно это значение в cbSizeHeader, иначе вернёт -1.</summary>
    internal static int HeaderSize => 8 + 2 * IntPtr.Size;

    public static bool Register(IntPtr hwnd) => Set(hwnd, RIDEV_INPUTSINK);
    public static void Unregister() => Set(IntPtr.Zero, RIDEV_REMOVE);

    private static bool Set(IntPtr hwnd, uint flags)
    {
        var d = new[] { new RAWINPUTDEVICE { UsagePage = 1, Usage = 6, Flags = flags, Target = flags == RIDEV_REMOVE ? IntPtr.Zero : hwnd } };
        return RegisterRawInputDevices(d, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
    }

    /// <summary>Состояние переключателя (мигающий индикатор): младший бит GetKeyState.</summary>
    public static bool IsToggled(int vk) => (GetKeyState(vk) & 1) != 0;

    /// <summary>WM_INPUT → код клавиши и «отпущена». false — не клавиатура или не удалось прочитать.</summary>
    public static bool TryRead(IntPtr hRawInput, out int vk, out bool isBreak)
    {
        vk = 0; isBreak = false;
        int header = HeaderSize;
        var buf = new byte[header + 16];   // + RAWKEYBOARD
        uint size = (uint)buf.Length;
        uint got = GetRawInputData(hRawInput, RID_INPUT, buf, ref size, (uint)header);
        if (got == uint.MaxValue || got < buf.Length) return false;
        return Parse(buf, header, out vk, out isBreak);
    }

    /// <summary>Разбор буфера RAWINPUT: dwType (4) … header … RAWKEYBOARD {MakeCode, Flags, Reserved, VKey, Message, Extra}.</summary>
    internal static bool Parse(byte[] buf, int headerSize, out int vk, out bool isBreak)
    {
        vk = 0; isBreak = false;
        if (buf.Length < headerSize + 10 || BitConverter.ToUInt32(buf, 0) != RIM_TYPEKEYBOARD) return false;
        isBreak = (BitConverter.ToUInt16(buf, headerSize + 2) & RI_KEY_BREAK) != 0;
        vk = BitConverter.ToUInt16(buf, headerSize + 6);
        return true;
    }
}
