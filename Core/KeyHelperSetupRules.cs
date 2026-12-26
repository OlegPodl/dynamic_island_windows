using System;
using System.Collections.Generic;
using System.IO;
using System.Security;

namespace DynamicIsland.Core;

/// <summary>Состояние помощника для экрана настроек.</summary>
public enum HelperStatus { NotInstalled, InstalledNotRunning, Running }

/// <summary>Итог установки/удаления помощника (то, что показывает кнопка в настройках).</summary>
public enum SetupResult { Ok, Cancelled, NoHelperFile, DifferentAccount, Failed }

/// <summary>Режим скрытого повышенного запуска пилюли: «DynamicIsland.exe helper-setup install|uninstall --sid S-…». Файл помощника повышенный запуск берёт из папки САМОГО себя.</summary>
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

    /// <summary>Разбор аргументов повышенного запуска: ровно «helper-setup install|uninstall --sid S-…». Источника-пути в аргументах нет (подмена между проверкой и копированием); всё остальное — отказ.</summary>
    public static bool TryParseArgs(string[] args, out SetupMode mode, out string sid)
    {
        mode = SetupMode.None; sid = "";
        if (args.Length != 4 || !args[0].Equals("helper-setup", StringComparison.OrdinalIgnoreCase) || args[2] != "--sid" || KeyHelperProtocol.PipeName(args[3]).Length == 0) return false;
        if (args[1].Equals("install", StringComparison.OrdinalIgnoreCase)) mode = SetupMode.Install;
        else if (args[1].Equals("uninstall", StringComparison.OrdinalIgnoreCase)) mode = SetupMode.Uninstall;
        else return false;
        sid = args[3];
        return true;
    }

    /// <summary>Подсказка для настроек: на чём держится доверие к помощнику.</summary>
    public const string TrustNote = "Помощник работает с правами администратора и доверен ровно настолько, насколько доверена папка пилюли в момент установки: кто может писать в неё, тот может подменить и саму пилюлю. Установка и обновление помощника требуют подтверждения UAC; у файла нет цифровой подписи, антивирус может на него ругаться.";

    /// <summary>Единственный настоящий TrustedInstaller; прочие S-1-5-80-* — просто сервисы и права не получают.</summary>
    public const string TrustedInstallerSid = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    /// <summary>Владелец папки и файла помощника: владелец неявно может менять права (WRITE_DAC), поэтому им должен быть SYSTEM, Администраторы или TrustedInstaller.</summary>
    public static bool IsOwnerTrusted(string? sid) => sid is "S-1-5-18" or "S-1-5-32-544" or TrustedInstallerSid;

    /// <summary>Права на запись в папку. Rights — FileSystemRights как число; Allow — разрешающая запись.</summary>
    public readonly record struct Ace(string Sid, bool Allow, int Rights, bool InheritOnly = false);

    // WriteData | AppendData | WriteExtendedAttributes | WriteAttributes | Delete | DeleteSubdirectoriesAndFiles | ChangePermissions | TakeOwnership
    // + сырые общие права, которые бывают в наследуемых ACE: GENERIC_ALL, GENERIC_WRITE, MAXIMUM_ALLOWED
    private const int WriteLike = 0x2 | 0x4 | 0x10 | 0x100 | 0x10000 | 0x40 | 0x40000 | 0x80000 | 0x10000000 | 0x40000000 | 0x02000000;

    /// <summary>Писать в папку помощника могут только SYSTEM, Администраторы и TrustedInstaller (и «создатель-владелец»). Любой другой с правом записи — папка не защищена.</summary>
    public static bool IsFolderProtected(IEnumerable<Ace> aces)
    {
        foreach (var a in aces)
        {
            if (!a.Allow || (a.Rights & WriteLike) == 0) continue; // ACE «только для вложенных» тоже считается: exe внутри папки её унаследует
            if (a.Sid is "S-1-5-18" or "S-1-5-32-544" or "S-1-3-0" or TrustedInstallerSid) continue;
            return false;
        }
        return true;
    }
}
