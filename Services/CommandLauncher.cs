using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>
/// Быстрый запуск команд (TV-28): список из commands.json, запуск только записи из списка по id.
/// Запуск без оболочки: UseShellExecute=false, аргументы по одному (ArgumentList), ни cmd, ни powershell.
/// Локальное API этот класс не вызывает — запускать можно только из UI пилюли.
/// </summary>
internal static class CommandLauncher
{
    internal static string FilePath(bool bench) =>
        Path.Combine(Path.GetDirectoryName(AppSettings.PathFor(bench))!, "commands.json");

    /// <summary>Читает список заново при каждом обращении: файл маленький, а правки владельца видны сразу.</summary>
    public static IReadOnlyList<LaunchCommand> Load()
    {
        try
        {
            var path = FilePath(BenchMode.IsOn);
            var info = new FileInfo(path);
            if (!info.Exists) return Array.Empty<LaunchCommand>();
            if (info.Length > CommandList.MaxFileBytes) { Log.Write("commands: file too big"); return Array.Empty<LaunchCommand>(); }
            return CommandList.Parse(File.ReadAllText(path), ResolveLink, File.Exists,
                (id, why) => Log.Write($"commands: skipped {id}: {why}"));
        }
        catch (Exception ex)
        {
            Log.Write($"commands: load failed: {ex.Message}");
            return Array.Empty<LaunchCommand>();
        }
    }

    /// <summary>Запускает команду из списка. false — такого id в списке нет или запуск не удался.</summary>
    public static bool Run(string? id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        var cmd = Load().FirstOrDefault(c => c.Id == id);
        if (cmd == null) return false;
        try
        {
            var psi = StartInfo(cmd);
            // В журнал — id и путь, не аргументы (там могут быть токены)
            Log.Write($"commands: run {cmd.Id} -> {cmd.ExePath}");
            using var p = Process.Start(psi);
            return p != null;
        }
        catch (Exception ex)
        {
            Log.Write($"commands: run {cmd.Id} failed: {ex.Message}");
            return false;
        }
    }

    internal static ProcessStartInfo StartInfo(LaunchCommand cmd)
    {
        var psi = new ProcessStartInfo(cmd.ExePath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(cmd.ExePath) ?? "",
        };
        foreach (var a in cmd.Args) psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>Целевой .exe ярлыка через WScript.Shell (аргументы ярлыка игнорируем).</summary>
    private static string? ResolveLink(string lnkPath)
    {
        object? shell = null, link = null;
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return null;
            shell = Activator.CreateInstance(t);
            link = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            return link?.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, link, null) as string;
        }
        catch { return null; }
        finally
        {
            if (link != null && System.Runtime.InteropServices.Marshal.IsComObject(link)) System.Runtime.InteropServices.Marshal.ReleaseComObject(link);
            if (shell != null && System.Runtime.InteropServices.Marshal.IsComObject(shell)) System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
        }
    }
}
