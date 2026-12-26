using System;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>
/// Клиент канала помощника перехвата (TV-148). Подключение = «перехват нужен» (помощник ставит хук), закрытие = «не нужен». От помощника читаем
/// только байты-действия (<see cref="KeyHelperProtocol"/>), в сторону помощника не пишем ничего. Подключаемся лишь к серверу, чей процесс — файл
/// помощника по ожидаемому пути (иначе другой процесс мог бы занять имя канала и слать нам «открой Start»).
/// </summary>
internal sealed class KeyHelperClient : IDisposable
{
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr p, uint flags, StringBuilder sb, ref int size);

    private readonly NamedPipeClientStream _pipe;
    private readonly CancellationTokenSource _cts = new();
    private int _disposed;

    private KeyHelperClient(NamedPipeClientStream pipe) { _pipe = pipe; }

    /// <summary>
    /// Подключиться и проверить сервер. null — помощника нет, канал чужой или не тот файл.
    /// <paramref name="testPipeName"/> — только для тестов (свой канал, чтобы не зависеть от настоящего помощника на машине); пилюля его не передаёт.
    /// </summary>
    public static KeyHelperClient? TryConnect(string expectedExe, Action<InterceptAction> onAction, Action onLost, string? testPipeName = null)
    {
        string name;
        try { name = testPipeName ?? KeyHelperProtocol.PipeName(WindowsIdentity.GetCurrent().User?.Value); } catch { return null; }
        if (name.Length == 0) return null;
        NamedPipeClientStream? pipe = null;
        try
        {
            pipe = new NamedPipeClientStream(".", name, PipeDirection.In, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
            pipe.Connect(50);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint pid) || !KeyHelperLocator.SamePath(ImagePath(pid), expectedExe))
            {
                pipe.Dispose();
                return null;
            }
            var c = new KeyHelperClient(pipe);
            _ = c.ReadLoopAsync(onAction, onLost);
            return c;
        }
        catch { try { pipe?.Dispose(); } catch { } return null; }
    }

    private async Task ReadLoopAsync(Action<InterceptAction> onAction, Action onLost)
    {
        var buf = new byte[1];
        try
        {
            while (!_cts.IsCancellationRequested && await _pipe.ReadAsync(buf, 0, 1, _cts.Token).ConfigureAwait(false) == 1)
                if (KeyHelperProtocol.TryDecode(buf[0], out var a)) onAction(a);
        }
        catch { }
        if (!_cts.IsCancellationRequested) { try { onLost(); } catch { } }
    }

    private static string? ImagePath(uint pid)
    {
        var p = OpenProcess(0x1000, false, pid);
        if (p == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024); int size = sb.Capacity;
            return QueryFullProcessImageNameW(p, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { CloseHandle(p); }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { _cts.Cancel(); } catch { }
        try { _pipe.Dispose(); } catch { }
    }
}
