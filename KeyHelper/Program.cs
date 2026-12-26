using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)] // библиотеки только из System32, даже если exe запущен не из своей защищённой папки

namespace DynamicIsland.KeyHelper;

/// <summary>
/// Помощник перехвата одиночного Win и Alt+Tab с повышенными правами (TV-148), чтобы наш Start и переключатель работали и поверх окон администратора
/// (там UIPI не пускает ни хук, ни вставку «маски» из обычного процесса). Умеет ровно одно: пока к каналу подключена пилюля, держит клавиатурный хук,
/// гонит автомат KeyIntercept и шлёт пилюле номера действий. Не принимает команд (то, что присылает клиент, отбрасывается), ничего не запускает,
/// без сети, без файлов, без журнала клавиш. Хук снимается, когда пилюля отключилась или спереди полноэкранное окно / окно выше нас по правам.
/// </summary>
internal static unsafe class Program
{
    private const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104, WM_QUIT = 0x0012;
    private const uint LLKHF_INJECTED = 0x10, LLKHF_ALTDOWN = 0x20;
    private const uint WM_WANT = 0x8001, WM_UNWANT = 0x8002;
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;

    [StructLayout(LayoutKind.Sequential)] private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public nuint dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nuint dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public nuint dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] private struct INPUT_UNION { [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public MOUSEINPUT mi; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public INPUT_UNION u; }
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public nint hwnd; public uint message; public nuint wParam; public nint lParam; public uint time; public int x, y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [StructLayout(LayoutKind.Sequential)] private struct SECURITY_ATTRIBUTES { public int nLength; public nint lpSecurityDescriptor; public int bInheritHandle; }
    [StructLayout(LayoutKind.Sequential)] private struct OVERLAPPED { public nuint Internal, InternalHigh; public uint Offset, OffsetHigh; public nint hEvent; }

    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SetWindowsHookExW(int id, nint proc, nint hMod, uint thread);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint CallNextHookEx(nint hook, int code, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SetWinEventHook(uint min, uint max, nint mod, nint proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int UnhookWinEvent(nint hook);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int PostThreadMessageW(uint thread, uint msg, nuint w, nint l);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint SendInput(uint n, INPUT* inputs, int size);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int AllowSetForegroundWindow(uint pid);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern int GetNamedPipeClientProcessId(nint pipe, out uint pid);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetWindowRect(nint h, out RECT r);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint MonitorFromWindow(nint h, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetMonitorInfoW(nint mon, ref MONITORINFO mi);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetClassNameW(nint h, char* buf, int n);
    [DllImport("shell32.dll", ExactSpelling = true)] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern int SetDefaultDllDirectories(uint flags);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint GetModuleHandleW(nint name);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint CreateEventW(nint sa, int manual, int initial, nint name);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern int SetEvent(nint h);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern int CloseHandle(nint h);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern uint WaitForMultipleObjects(uint n, nint* handles, int all, uint ms);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint CreateNamedPipeW(char* name, uint openMode, uint pipeMode, uint maxInst, uint outBuf, uint inBuf, uint timeout, SECURITY_ATTRIBUTES* sa);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern int ConnectNamedPipe(nint pipe, OVERLAPPED* ov);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern int DisconnectNamedPipe(nint pipe);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern int ReadFile(nint h, byte* buf, uint n, out uint read, OVERLAPPED* ov);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern int WriteFile(nint h, byte* buf, uint n, out uint written, OVERLAPPED* ov);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern int GetOverlappedResult(nint h, OVERLAPPED* ov, out uint transferred, int wait);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern int CancelIoEx(nint h, OVERLAPPED* ov);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern int GetLastError();
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint CreateMutexW(nint sa, int initialOwner, char* name);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint LocalFree(nint mem);
    [DllImport("advapi32.dll", ExactSpelling = true)] private static extern int ConvertStringSecurityDescriptorToSecurityDescriptorW(char* sddl, uint rev, out nint sd, nint size);

    private static nint _kb, _fg;
    private static volatile uint _clientPid; // PID подключённого клиента канала (пилюля); ввод получает помощник, а выводить окно вперёд будет пилюля — даём ей это право
    private static uint _mainThread;
    private static volatile bool _wanted;
    private static KeyIntercept _auto = new();
    private static readonly object Gate = new();
    private static bool _fsAtDown, _higherAtDown;
    private static nint _queueEvent;
    private static readonly System.Collections.Generic.Queue<byte> Out = new();

    [STAThread]
    private static int Main()
    {
        SetDefaultDllDirectories(0x00000800); // LOAD_LIBRARY_SEARCH_SYSTEM32
        string sid;
        try { sid = WindowsIdentity.GetCurrent().User?.Value ?? ""; } catch { return 2; }
        var pipeName = KeyHelperProtocol.PipeName(sid);
        if (pipeName.Length == 0) return 2;

        // один помощник на пользователя
        fixed (char* mn = "Local\\DynamicIsland.KeyHelper")
        {
            var m = CreateMutexW(0, 1, mn);
            if (m == 0 || GetLastError() == 183 /* ERROR_ALREADY_EXISTS */) return 0;
        }

        _mainThread = GetCurrentThreadId();
        _queueEvent = CreateEventW(0, 0, 0, 0);
        var server = new Thread(() => PipeServer(@"\\.\pipe\" + pipeName, KeyHelperProtocol.PipeSddl(sid))) { IsBackground = true, Name = "keyhelper-pipe" };
        server.Start();

        _fg = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, 0, (nint)(delegate* unmanaged<nint, uint, nint, int, int, uint, uint, void>)&OnForeground, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        while (GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            if (msg.message == WM_WANT) { _wanted = true; Reevaluate(); }
            else if (msg.message == WM_UNWANT) { _wanted = false; Reevaluate(); }
        }
        Uninstall();
        if (_fg != 0) UnhookWinEvent(_fg);
        return 0;
    }

    // ---- хук (поток сообщений) ----

    private static void Reevaluate()
    {
        bool fs = Fullscreen();
        if (_wanted && !fs && _kb == 0)
        {
            lock (Gate) _auto = new KeyIntercept();
            _kb = SetWindowsHookExW(WH_KEYBOARD_LL, (nint)(delegate* unmanaged<int, nuint, nint, nint>)&HookProc, GetModuleHandleW(0), 0);
        }
        else if ((!_wanted || fs) && _kb != 0) Uninstall();
    }

    private static void Uninstall()
    {
        if (_kb == 0) return;
        UnhookWindowsHookEx(_kb); _kb = 0;
        InterceptAction a; lock (Gate) a = _auto.Reset();
        if (KeyHelperProtocol.ShouldSend(a)) Enqueue(a);
    }

    [UnmanagedCallersOnly]
    private static void OnForeground(nint hook, uint ev, nint hwnd, int obj, int child, uint thread, uint time) => Reevaluate();

    [UnmanagedCallersOnly]
    private static nint HookProc(int code, nuint wParam, nint lParam)
    {
        try
        {
            if (code >= 0)
            {
                var k = (KBDLLHOOKSTRUCT*)lParam;
                int msg = (int)wParam;
                bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
                bool injected = (k->flags & LLKHF_INJECTED) != 0;
                bool altCtx = (k->flags & LLKHF_ALTDOWN) != 0;
                bool modKey = !injected && down && (k->vkCode is 0x5B or 0x5C or 0xA4 or 0xA5 or 0x12);
                InterceptResult r;
                lock (Gate)
                {
                    if (modKey && !_auto.ModifierHeld) { _fsAtDown = Fullscreen(); _higherAtDown = ForegroundElevation.HigherThanUs(); }
                    r = _auto.OnKey((int)k->vkCode, down, injected, k->time, altCtx, modKey ? IsPhysicallyDown : null);
                }
                var d = InterceptDecision.Decide(r, _fsAtDown, _higherAtDown);
                if (d.ResetAndPass)
                {
                    lock (Gate) _auto.Reset();
                    return CallNextHookEx(0, code, wParam, lParam);
                }
                if (d.InjectMask) InjectMask();
                if (KeyHelperProtocol.ShouldSend(d.Action))
                {
                    uint cp = _clientPid;
                    if (cp != 0) AllowSetForegroundWindow(cp); // иначе SetForegroundWindow пилюли отказывает (ввод был у помощника) и кнопка окна лишь мигает
                    Enqueue(d.Action);
                }
                if (d.Swallow) return 1;
            }
        }
        catch { try { lock (Gate) _auto.Reset(); } catch { } }
        return CallNextHookEx(0, code, wParam, lParam);
    }

    private static bool IsPhysicallyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static void InjectMask()
    {
        INPUT* inp = stackalloc INPUT[2];
        inp[0] = new INPUT { type = 1, u = new INPUT_UNION { ki = new KEYBDINPUT { wVk = KeyIntercept.VkMask } } };
        inp[1] = new INPUT { type = 1, u = new INPUT_UNION { ki = new KEYBDINPUT { wVk = KeyIntercept.VkMask, dwFlags = 2 } } };
        SendInput(2, inp, sizeof(INPUT));
    }

    /// <summary>Полноэкранное окно (игра) спереди: как в пилюле, но без настроек пилюли (браузерный F11 считается полноэкранным).</summary>
    private static bool Fullscreen()
    {
        try
        {
            if (SHQueryUserNotificationState(out int s) != 0 || !FullscreenRules.IsBusyState(s)) return false;
            var fg = GetForegroundWindow();
            if (fg == 0 || GetWindowRect(fg, out var r) == 0) return false;
            var mi = new MONITORINFO { cbSize = sizeof(MONITORINFO) };
            if (GetMonitorInfoW(MonitorFromWindow(fg, 2), ref mi) == 0) return false;
            char* cls = stackalloc char[256];
            string? c = GetClassNameW(fg, cls, 256) > 0 ? new string(cls) : null;
            return FullscreenRules.ShouldHide(s, new ScreenRect(r.L, r.T, r.R, r.B), new ScreenRect(mi.rcMonitor.L, mi.rcMonitor.T, mi.rcMonitor.R, mi.rcMonitor.B), c, false);
        }
        catch { return false; }
    }

    // ---- канал (отдельный поток) ----

    private static void Enqueue(InterceptAction a)
    {
        lock (Out) { if (Out.Count < 64) Out.Enqueue(KeyHelperProtocol.Encode(a)); }
        SetEvent(_queueEvent);
    }

    /// <summary>
    /// Один клиент за раз. Подключился — просим основной поток поставить хук; отключился — снять. Клиент ничего не командует: его байты читаются
    /// только чтобы заметить обрыв, значение отбрасывается. Всё на одном потоке через overlapped-ввод-вывод (синхронный Read блокировал бы Write).
    /// </summary>
    private static void PipeServer(string name, string sddl)
    {
        nint sd = 0;
        try
        {
            fixed (char* sp = sddl)
                if (ConvertStringSecurityDescriptorToSecurityDescriptorW(sp, 1, out sd, 0) == 0) return;
            var sa = new SECURITY_ATTRIBUTES { nLength = sizeof(SECURITY_ATTRIBUTES), lpSecurityDescriptor = sd, bInheritHandle = 0 };
            // FIRST_PIPE_INSTANCE: если имя уже занято чужим процессом, канал не создаём (подмену сервера не допускаем); PIPE_REJECT_REMOTE_CLIENTS.
            // Экземпляр создаётся ОДИН раз и живёт всё время: после отключения клиента его только «отсоединяют» и ждут следующего, имя ни на миг не освобождается
            nint pipe;
            fixed (char* np = name)
                pipe = CreateNamedPipeW(np, 0x3 | 0x40000000 | 0x00080000u, 0x0 | 0x0 | 0x8, 1, 64, 64, 0, &sa);
            if (pipe == -1) return;
            while (true) { Serve(pipe); DisconnectNamedPipe(pipe); Thread.Sleep(100); } // пауза — чтобы постоянная ошибка не крутила процессор
        }
        finally { if (sd != 0) LocalFree(sd); }
    }

    private static void Serve(nint pipe)
    {
        nint evConn = CreateEventW(0, 1, 0, 0), evRead = CreateEventW(0, 1, 0, 0), evWrite = CreateEventW(0, 1, 0, 0);
        try
        {
            var ov = new OVERLAPPED { hEvent = evConn };
            ConnectNamedPipe(pipe, &ov);
            int err = GetLastError();
            if (err == 997 /* ERROR_IO_PENDING */) { if (WaitForMultipleObjects(1, &evConn, 0, 0xFFFFFFFF) != 0) return; }
            else if (err != 535 /* ERROR_PIPE_CONNECTED */) return;

            _clientPid = GetNamedPipeClientProcessId(pipe, out uint cpid) != 0 ? cpid : 0;
            PostThreadMessageW(_mainThread, WM_WANT, 0, 0);
            try
            {
                byte rb = 0;
                var rov = new OVERLAPPED { hEvent = evRead };
                nint* waits = stackalloc nint[2];
                waits[0] = evRead; waits[1] = _queueEvent;
                bool readPending = false;
                while (true)
                {
                    if (!readPending)
                    {
                        rov = new OVERLAPPED { hEvent = evRead };
                        if (ReadFile(pipe, &rb, 1, out _, &rov) == 0 && GetLastError() != 997) return; // обрыв
                        readPending = true;
                    }
                    uint w = WaitForMultipleObjects(2, waits, 0, 0xFFFFFFFF);
                    if (w == 0)
                    {
                        // клиент что-то прислал или закрылся: если успешно прочитали байт — выбрасываем и читаем дальше; ошибка = обрыв
                        if (GetOverlappedResult(pipe, &rov, out uint got, 0) == 0) return;
                        readPending = false;
                    }
                    else if (w == 1)
                    {
                        while (true)
                        {
                            byte b;
                            lock (Out) { if (Out.Count == 0) break; b = Out.Dequeue(); }
                            var wov = new OVERLAPPED { hEvent = evWrite };
                            if (WriteFile(pipe, &b, 1, out _, &wov) == 0)
                            {
                                if (GetLastError() != 997) return;
                                if (GetOverlappedResult(pipe, &wov, out _, 1) == 0) return;
                            }
                        }
                    }
                    else return;
                }
            }
            finally
            {
                _clientPid = 0;
                CancelIoEx(pipe, null);
                DisconnectNamedPipe(pipe);
                PostThreadMessageW(_mainThread, WM_UNWANT, 0, 0);
                lock (Out) Out.Clear();
            }
        }
        finally { CloseHandle(evConn); CloseHandle(evRead); CloseHandle(evWrite); }
    }
}

