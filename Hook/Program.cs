using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using DynamicIsland.Core;

namespace DynamicIsland.Hook;

/// <summary>
///   DynamicIsland.Hook.exe                    — хук Claude Code (JSON события в stdin)
///   DynamicIsland.Hook.exe statusline         — строка статуса Claude Code (JSON сессии в stdin)
///   DynamicIsland.Hook.exe notify "Заголовок" ["Текст"] ["Приложение"]
/// Всегда завершается быстро; если пилюля не запущена, просто выходит.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        // notify: коды выхода те же, что у DynamicIsland.exe notify (ApiClient.Notify)
        if (args.Length > 0 && args[0].Equals("notify", StringComparison.OrdinalIgnoreCase))
            return ApiClient.Notify(args);

        // statusline: строка статуса Claude Code, заодно отправляет пилюле лимит подписки
        if (args.Length > 0 && args[0].Equals("statusline", StringComparison.OrdinalIgnoreCase))
            return StatusLineCommand.Run();

        try
        {
            var msg = new JsonObject { ["type"] = "claude", ["event"] = HookEvent.Slim(ReadStdinJson()) };
            // Откуда пришёл хук: по этому пилюля найдёт окно терминала с Claude
            try
            {
                var hwnd = GetParentConsoleWindow();
                if (hwnd != 0) msg["hwnd"] = hwnd;
                var pids = new JsonArray();
                foreach (var pid in GetAncestors()) { JsonNode? n = JsonValue.Create(pid); pids.Add(n); }
                msg["pids"] = pids;
            }
            catch { }
            ApiClient.Send(msg.ToJsonString());
        }
        catch
        {
            // Claude мешать нельзя: хук всегда завершается с 0
        }
        return 0;
    }

    /// <summary>stdin как UTF-8 (Claude Code пишет UTF-8; Console.In читал бы в OEM-кодировке), без BOM.</summary>
    private static JsonNode? ReadStdinJson()
    {
        if (!Console.IsInputRedirected) return null;
        using var stdin = Console.OpenStandardInput();
        using var ms = new System.IO.MemoryStream();
        stdin.CopyTo(ms);
        var text = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        try { return JsonNode.Parse(text); } catch { return JsonValue.Create(text); }
    }
    // ---------- откуда вызван хук ----------

    private const uint AttachParentProcess = 0xFFFFFFFF;
    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll")] private static extern bool AttachConsole(uint processId);
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();
    [DllImport("kernel32.dll")] private static extern IntPtr GetConsoleWindow();
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr h, int infoClass, ref ProcessBasicInformation info, int size, out int ret);

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessBasicInformation
    {
        public IntPtr ExitStatus, PebBaseAddress, AffinityMask, BasePriority, UniqueProcessId, InheritedFromUniqueProcessId;
    }

    /// <summary>Окно консоли, в которой работает Claude (у Windows Terminal это скрытое окно ConPTY, его владелец — вкладка терминала).</summary>
    private static long GetParentConsoleWindow()
    {
        if (!AttachConsole(AttachParentProcess)) return 0;
        try { return GetConsoleWindow().ToInt64(); }
        finally { FreeConsole(); }
    }

    /// <summary>Родительские процессы, ближайший первым: claude → оболочка → терминал / VS Code.</summary>
    private static List<int> GetAncestors()
    {
        var result = new List<int>();
        int pid = Environment.ProcessId;
        for (int i = 0; i < 12; i++)
        {
            var h = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (h == IntPtr.Zero) break;
            var info = new ProcessBasicInformation();
            int status = NtQueryInformationProcess(h, 0, ref info, Marshal.SizeOf<ProcessBasicInformation>(), out _);
            CloseHandle(h);
            if (status != 0) break;
            int parent = (int)info.InheritedFromUniqueProcessId;
            if (parent <= 4 || result.Contains(parent)) break;
            result.Add(parent);
            pid = parent;
        }
        return result;
    }
}
