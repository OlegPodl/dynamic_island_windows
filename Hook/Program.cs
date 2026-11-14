using System;
using System.Collections.Generic;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using DynamicIsland.Core;

namespace DynamicIsland.Hook;

/// <summary>
///   DynamicIsland.Hook.exe                    — хук Claude Code (JSON события в stdin)
///   DynamicIsland.Hook.exe notify "Заголовок" ["Текст"] ["Приложение"]
/// Всегда завершается быстро; если пилюля не запущена, просто выходит.
/// </summary>
internal static class Program
{
    private const string PipeName = "DynamicIsland.Api";

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length > 0 && args[0].Equals("notify", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 2) return 1;
                Send(new JsonObject
                {
                    ["type"] = "notify",
                    ["title"] = args[1],
                    ["body"] = args.Length > 2 ? args[2] : null,
                    ["app"] = args.Length > 3 ? args[3] : null,
                }.ToJsonString());
                return 0;
            }

            var ev = HookEvent.Slim(ReadStdinJson());
            var msg = new JsonObject { ["type"] = "claude", ["event"] = ev };
            // Откуда пришёл хук: по этому пилюля найдёт окно терминала с Claude
            try
            {
                var hwnd = GetParentConsoleWindow();
                if (hwnd != 0) msg["hwnd"] = hwnd;
                var pids = new JsonArray();
                foreach (var pid in GetAncestors()) pids.Add(pid);
                msg["pids"] = pids;
            }
            catch { }
            Send(msg.ToJsonString());
        }
        catch
        {
            // пилюля не запущена — ничего страшного, Claude мешать нельзя
        }
        return 0;
    }

    private static void Send(string json)
    {
        // CurrentUserOnly: подключаемся только к каналу, созданному тем же пользователем (не к подменённому)
        using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
        client.Connect(300);
        var bytes = Encoding.UTF8.GetBytes(json);
        client.Write(bytes, 0, bytes.Length);
        client.Flush();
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
