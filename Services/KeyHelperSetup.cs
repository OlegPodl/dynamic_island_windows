using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>
/// Установка, статус и удаление помощника перехвата (TV-148). Для экрана настроек: <see cref="GetStatus"/>, <see cref="InstallAsync"/>, <see cref="UninstallAsync"/>.
/// Ставит и удаляет НЕ пилюля, а её повышенный запуск «DynamicIsland.exe helper-setup …» — после согласия пользователя в окне UAC. Помощник сам ничего не ставит.
/// Куда: Program Files\DynamicIsland (обычный процесс туда писать не может — иначе подмена exe дала бы права администратора через Планировщик).
/// Задача Планировщика указывает ровно на этот путь; путь из переменной стенда сюда никогда не попадает.
/// </summary>
public static class KeyHelperSetup
{
    private static string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

    /// <summary>Установлен ли помощник и работает ли (по наличию файла и канала; задачу Планировщика не опрашиваем — это процесс). Быстро, без повышения.</summary>
    public static HelperStatus GetStatus()
    {
        try
        {
            if (!File.Exists(KeyHelperSetupRules.InstallPath(ProgramFiles))) return HelperStatus.NotInstalled;
            var name = KeyHelperProtocol.PipeName(WindowsIdentity.GetCurrent().User?.Value);
            return name.Length > 0 && File.Exists(@"\\.\pipe\" + name) ? HelperStatus.Running : HelperStatus.InstalledNotRunning;
        }
        catch { return HelperStatus.NotInstalled; }
    }

    /// <summary>Файл помощника, лежащий рядом с пилюлей (его кладёт сборка). null — рядом нет.</summary>
    public static string? SourcePath()
    {
        var dir = Path.GetDirectoryName(Environment.ProcessPath);
        var p = dir == null ? null : Path.Combine(dir, KeyHelperProtocol.HelperExeName);
        return p != null && File.Exists(p) ? p : null;
    }

    public static Task<SetupResult> InstallAsync()
    {
        var src = SourcePath();
        if (src == null) return Task.FromResult(SetupResult.NoHelperFile);
        return RunElevatedAsync("install");
    }

    public static Task<SetupResult> UninstallAsync() => RunElevatedAsync("uninstall");

    private static Task<SetupResult> RunElevatedAsync(string mode) => Task.Run(() =>
    {
        try
        {
            var sid = WindowsIdentity.GetCurrent().User?.Value;
            if (sid == null || Environment.ProcessPath is not { } self) return SetupResult.Failed;
            var psi = new ProcessStartInfo(self) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
            foreach (var a in new[] { "helper-setup", mode, "--sid", sid }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p == null) return SetupResult.Failed;
            if (!p.WaitForExit(60000)) return SetupResult.Failed;
            return p.ExitCode switch
            {
                SetupExit.Ok => SetupResult.Ok,
                SetupExit.NoSource => SetupResult.NoHelperFile,
                SetupExit.DifferentAccount => SetupResult.DifferentAccount,
                _ => SetupResult.Failed,
            };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return SetupResult.Cancelled; } // отказ в окне UAC
        catch (Exception ex) { Log.Write("helper setup failed: " + ex.GetType().Name); return SetupResult.Failed; }
    });

    // ---- повышенный запуск (работает от имени администратора, живёт секунды) ----

    /// <summary>
    /// Точка входа повышенного запуска. Принимает только точную форму аргументов; код завершения — <see cref="SetupExit"/>.
    /// Журнал здесь НЕ используется вообще: он пишет в пользовательскую папку, а запись/переименование от имени администратора в папке, куда может писать
    /// обычный процесс, — путь к подмене файлов (junction/symlink). Результат — только код выхода.
    /// </summary>
    public static int RunWorker(string[] args)
    {
        if (!KeyHelperSetupRules.TryParseArgs(args, out var mode, out var sid)) return SetupExit.BadArgs;
        try
        {
            // установку согласовал пользователь с этой учётной записью; другой администратор в окне UAC — отказ (иначе помощник запустился бы не от неё)
            if (WindowsIdentity.GetCurrent().User?.Value != sid) return SetupExit.DifferentAccount;
            return mode == SetupMode.Install ? Install(sid) : Uninstall();
        }
        catch { return SetupExit.TaskFailed; }
    }

    private static int Install(string sid)
    {
        // файл помощника — из папки самого повышенного процесса (то же место, которое пользователь подтвердил в UAC), не из аргумента
        var src = SourcePath();
        if (src == null || new FileInfo(src).Length is 0 or > 30_000_000) return SetupExit.NoSource;
        var dir = KeyHelperSetupRules.InstallDir(ProgramFiles);
        var dest = KeyHelperSetupRules.InstallPath(ProgramFiles);
        StopHelper(dest);
        Directory.CreateDirectory(dir);
        if (!IsProtected(dir)) return SetupExit.FolderNotProtected;
        try
        {
            var tmp = dest + ".new";
            File.Copy(src, tmp, true);
            File.Move(tmp, dest, true);
        }
        catch { return SetupExit.CopyFailed; }
        // файл должен остаться защищённым и после копирования (унаследованные права папки)
        if (!IsProtected(dest)) { TryDelete(dest); return SetupExit.FolderNotProtected; }

        // XML кладём в защищённую папку, а не в %TEMP%: иначе между записью и чтением его мог бы подменить обычный процесс
        var xml = Path.Combine(dir, "task.xml");
        File.WriteAllText(xml, KeyHelperSetupRules.TaskXml(sid, dest), System.Text.Encoding.Unicode);
        try
        {
            if (Schtasks("/Create", "/TN", KeyHelperSetupRules.TaskName, "/XML", xml, "/F") != 0) { TryDelete(dest); return SetupExit.TaskFailed; }
        }
        finally { TryDelete(xml); }
        Schtasks("/Run", "/TN", KeyHelperSetupRules.TaskName);
        return SetupExit.Ok;
    }

    private static int Uninstall()
    {
        var dest = KeyHelperSetupRules.InstallPath(ProgramFiles);
        Schtasks("/End", "/TN", KeyHelperSetupRules.TaskName);
        Schtasks("/Delete", "/TN", KeyHelperSetupRules.TaskName, "/F");
        StopHelper(dest);
        TryDelete(dest);
        try { var dir = KeyHelperSetupRules.InstallDir(ProgramFiles); if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
        return File.Exists(dest) ? SetupExit.TaskFailed : SetupExit.Ok;
    }

    /// <summary>Права и владелец защищены: писать — только SYSTEM/Администраторы/TrustedInstaller, владелец из них же. Чужой владелец один раз пробуем заменить на Администраторов.</summary>
    private static bool IsProtected(string path)
    {
        if (!KeyHelperSetupRules.IsFolderProtected(ReadAces(path))) return false;
        if (KeyHelperSetupRules.IsOwnerTrusted(OwnerOf(path))) return true;
        try
        {
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            if (Directory.Exists(path)) { var d = new DirectoryInfo(path); var sec = d.GetAccessControl(); sec.SetOwner(admins); d.SetAccessControl(sec); }
            else { var f = new FileInfo(path); var sec = f.GetAccessControl(); sec.SetOwner(admins); f.SetAccessControl(sec); }
        }
        catch { return false; }
        return KeyHelperSetupRules.IsOwnerTrusted(OwnerOf(path)) && KeyHelperSetupRules.IsFolderProtected(ReadAces(path));
    }

    private static string? OwnerOf(string path)
    {
        FileSystemSecurity sec = Directory.Exists(path) ? new DirectoryInfo(path).GetAccessControl() : new FileInfo(path).GetAccessControl();
        return sec.GetOwner(typeof(SecurityIdentifier))?.Value;
    }

    private static IEnumerable<KeyHelperSetupRules.Ace> ReadAces(string path)
    {
        FileSystemSecurity sec = Directory.Exists(path) ? new DirectoryInfo(path).GetAccessControl() : new FileInfo(path).GetAccessControl();
        foreach (FileSystemAccessRule r in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            yield return new KeyHelperSetupRules.Ace(r.IdentityReference.Value, r.AccessControlType == AccessControlType.Allow, (int)r.FileSystemRights, r.PropagationFlags.HasFlag(PropagationFlags.InheritOnly));
    }

    /// <summary>Закрыть запущенного помощника, чьё образ-файл — именно наш путь (чужие процессы с тем же именем не трогаем).</summary>
    private static void StopHelper(string exePath)
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(KeyHelperProtocol.HelperExeName)))
        {
            try
            {
                if (KeyHelperLocator.SamePath(p.MainModule?.FileName, exePath)) { p.Kill(); p.WaitForExit(3000); }
            }
            catch { }
            finally { p.Dispose(); }
        }
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch { } }

    private static int Schtasks(params string[] args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
        p.WaitForExit(15000);
        return p.HasExited ? p.ExitCode : -1;
    }
}
