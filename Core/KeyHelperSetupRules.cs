using System;
using System.Collections.Generic;
using System.IO;
using System.Security;

namespace DynamicIsland.Core;

/// <summary>Состояние помощника для экрана настроек.</summary>
public enum HelperStatus { NotInstalled, InstalledNotRunning, Running }

/// <summary>Итог установки/удаления помощника (то, что показывает кнопка в настройках).</summary>
public enum SetupResult { Ok, Cancelled, NoHelperFile, DifferentAccount, Failed }

/// <summary>Режим скрытого повышенного запуска пилюли: «DynamicIsland.exe helper-setup install|uninstall --sid S-… [--src путь]».</summary>
public enum SetupMode { None, Install, Uninstall }

/// <summary>Коды завершения повышенного запуска.</summary>
public static class SetupExit
{
    public const int Ok = 0, BadArgs = 10, NoSource = 11, FolderNotProtected = 12, TaskFailed = 13, CopyFailed = 14, DifferentAccount = 15;
}

/// <summary>
/// Чистые правила установки помощника перехвата (TV-148): куда ставим, как выглядит задача Планировщика, что считается защищённой папкой.
/// Установка делает только повышенный запуск пилюли с согласием UAC; помощник сам ничего не ставит.
/// </summary>
public static class KeyHelperSetupRules
{
    public const string TaskName = "DynamicIsland.KeyHelper";
    public const string FolderName = "DynamicIsland";

    public static string InstallDir(string programFiles) => Path.Combine(programFiles, FolderName);
    public static string InstallPath(string programFiles) => Path.Combine(InstallDir(programFiles), KeyHelperProtocol.HelperExeName);

    /// <summary>XML задачи: при входе ЭТОГО пользователя запускать ровно указанный exe с наивысшими правами (без запроса UAC), один экземпляр, без лимита времени.</summary>
    public static string TaskXml(string userSid, string exePath)
    {
        var sid = SecurityElement.Escape(userSid);
        var exe = SecurityElement.Escape(exePath);
        return $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><Description>Dynamic Island: помощник перехвата Win и Alt+Tab поверх окон администратора</Description></RegistrationInfo>
  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{sid}</UserId></LogonTrigger></Triggers>
  <Principals><Principal id=""Author""><UserId>{sid}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Enabled>true</Enabled>
  </Settings>
  <Actions Context=""Author""><Exec><Command>{exe}</Command></Exec></Actions>
</Task>";
    }

    /// <summary>Разбор аргументов повышенного запуска. Принимается только точная форма; всё остальное — отказ.</summary>
    public static bool TryParseArgs(string[] args, out SetupMode mode, out string sid, out string? src)
    {
        mode = SetupMode.None; sid = ""; src = null;
        if (args.Length < 4 || !args[0].Equals("helper-setup", StringComparison.OrdinalIgnoreCase)) return false;
        if (args[1].Equals("install", StringComparison.OrdinalIgnoreCase)) mode = SetupMode.Install;
        else if (args[1].Equals("uninstall", StringComparison.OrdinalIgnoreCase)) mode = SetupMode.Uninstall;
        else return false;
        if (args[2] != "--sid" || KeyHelperProtocol.PipeName(args[3]).Length == 0) { mode = SetupMode.None; return false; }
        sid = args[3];
        if (args.Length == 4) { if (mode == SetupMode.Uninstall) return true; mode = SetupMode.None; return false; }
        if (mode != SetupMode.Install || args.Length != 6 || args[4] != "--src") { mode = SetupMode.None; return false; }
        src = args[5];
        if (!string.Equals(Path.GetFileName(src), KeyHelperProtocol.HelperExeName, StringComparison.OrdinalIgnoreCase) || !Path.IsPathRooted(src)) { mode = SetupMode.None; return false; }
        return true;
    }

    /// <summary>Права на запись в папку. Rights — FileSystemRights как число; Allow — разрешающая запись.</summary>
    public readonly record struct Ace(string Sid, bool Allow, int Rights, bool InheritOnly = false);

    // WriteData | AppendData | WriteExtendedAttributes | WriteAttributes | Delete | DeleteSubdirectoriesAndFiles | ChangePermissions | TakeOwnership
    private const int WriteLike = 0x2 | 0x4 | 0x10 | 0x100 | 0x10000 | 0x40 | 0x40000 | 0x80000;

    /// <summary>Писать в папку помощника могут только SYSTEM, Администраторы и TrustedInstaller (и «создатель-владелец»). Любой другой с правом записи — папка не защищена.</summary>
    public static bool IsFolderProtected(IEnumerable<Ace> aces)
    {
        foreach (var a in aces)
        {
            if (!a.Allow || (a.Rights & WriteLike) == 0) continue; // ACE «только для вложенных» тоже считается: exe внутри папки её унаследует
            if (a.Sid is "S-1-5-18" or "S-1-5-32-544" or "S-1-3-0" || a.Sid.StartsWith("S-1-5-80-", StringComparison.Ordinal)) continue;
            return false;
        }
        return true;
    }
}
