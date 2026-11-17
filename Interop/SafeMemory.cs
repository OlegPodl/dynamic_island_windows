using System;
using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

/// <summary>Чтение по адресу из сообщения окна, которое мог прислать и чужой процесс: на плохом адресе вернёт false
/// (ReadProcessMemory на себя), а не уронит процесс AccessViolation.</summary>
internal static class SafeMemory
{
    public static bool TryRead(IntPtr address, byte[] buffer) =>
        address != IntPtr.Zero
        && ReadProcessMemory(GetCurrentProcess(), address, buffer, buffer.Length, out var read)
        && (long)read == buffer.Length;

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out UIntPtr read);
}
