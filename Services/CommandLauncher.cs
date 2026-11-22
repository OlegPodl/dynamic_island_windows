using System;
using System.Collections.Generic;
using System.ComponentModel;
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
        // В журнал — id и путь, не аргументы (там могут быть токены)
        return CommandList.RunSteps(cmd, StartStep, Log.Write) > 0;
    }

    private static bool StartStep(LaunchStep step)
    {
        Log.Write($"commands: run -> {step.ExePath}");
        try
        {
            using var p = Process.Start(StartInfo(step));
            return p != null;
        }
        catch (Win32Exception ex) when (NeedsElevation(ex))
        {
            // Манифест requireAdministrator: UAC-окно по явному клику пользователя, тот же проверенный .exe
            Log.Write($"commands: elevating {step.ExePath}");
            using var p = Process.Start(ElevatedStartInfo(step));
            return p != null;
        }
    }

    internal const int ErrorElevationRequired = 740;
    internal static bool NeedsElevation(Win32Exception ex) => ex.NativeErrorCode == ErrorElevationRequired;

    internal static ProcessStartInfo StartInfo(LaunchCommand cmd) => StartInfo(cmd.Steps[0]);

    internal static ProcessStartInfo StartInfo(LaunchStep step)
    {
        var psi = new ProcessStartInfo(step.ExePath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(step.ExePath) ?? "",
        };
        foreach (var a in step.Args) psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>Повышение: тот же .exe, глагол runas. Оболочка здесь только для UAC, другого файла она не запустит.</summary>
    internal static ProcessStartInfo ElevatedStartInfo(LaunchStep step) => new(step.ExePath)
    {
        UseShellExecute = true,
        Verb = "runas",
        WorkingDirectory = Path.GetDirectoryName(step.ExePath) ?? "",
        Arguments = QuoteArgs(step.Args),
    };

    /// <summary>Склейка аргументов по правилам CommandLineToArgvW (кавычки и обратные слэши).</summary>
    internal static string QuoteArgs(IReadOnlyList<string> args)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var a in args)
        {
            if (sb.Length > 0) sb.Append(' ');
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) { sb.Append(a); continue; }
            sb.Append('"');
            int bs = 0;
            foreach (var c in a)
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append('"'); }
                else { sb.Append('\\', bs); sb.Append(c); }
                bs = 0;
            }
            sb.Append('\\', bs * 2);
            sb.Append('"');
        }
        return sb.ToString();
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
