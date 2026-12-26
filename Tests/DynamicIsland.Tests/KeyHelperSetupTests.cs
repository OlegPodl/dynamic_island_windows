using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class KeyHelperSetupRulesTests
{
    private const string Sid = "S-1-5-21-111-222-333-1001";
    private static readonly string Exe = @"C:\Program Files\DynamicIsland\" + KeyHelperProtocol.HelperExeName;

    [Fact]
    public void InstallPaths_AreUnderProgramFiles()
    {
        Assert.Equal(@"C:\Program Files\DynamicIsland", KeyHelperSetupRules.InstallDir(@"C:\Program Files"));
        Assert.Equal(Exe, KeyHelperSetupRules.InstallPath(@"C:\Program Files"));
    }

    [Fact]
    public void TaskXml_RunsExactExe_AtLogon_OfThisUser_WithHighestRights_NoOtherActions()
    {
        var doc = XDocument.Parse(KeyHelperSetupRules.TaskXml(Sid, Exe));
        XNamespace n = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal(Exe, Assert.Single(doc.Descendants(n + "Command")).Value);
        Assert.Single(doc.Descendants(n + "Exec"));
        Assert.Equal("HighestAvailable", doc.Descendants(n + "RunLevel").Single().Value);
        Assert.Equal(Sid, doc.Descendants(n + "LogonTrigger").Single().Element(n + "UserId")!.Value);
        Assert.Equal(Sid, doc.Descendants(n + "Principal").Single().Element(n + "UserId")!.Value);
        Assert.Equal("InteractiveToken", doc.Descendants(n + "LogonType").Single().Value); // не пароль и не SYSTEM
        Assert.Equal("IgnoreNew", doc.Descendants(n + "MultipleInstancesPolicy").Single().Value);
        Assert.Empty(doc.Descendants(n + "Arguments"));
        Assert.Empty(doc.Descendants(n + "TimeTrigger"));
    }

    [Fact]
    public void TaskXml_EscapesPath_SoItCannotInjectActions()
    {
        var evil = @"C:\x</Command></Exec><Exec><Command>calc.exe";
        var doc = XDocument.Parse(KeyHelperSetupRules.TaskXml(Sid, evil));
        XNamespace n = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal(evil, Assert.Single(doc.Descendants(n + "Command")).Value);
        Assert.Single(doc.Descendants(n + "Exec"));
    }

    [Theory]
    [InlineData("install", true, true)]
    [InlineData("uninstall", true, true)]
    [InlineData("INSTALL", true, true)]
    [InlineData("reinstall", true, false)]
    [InlineData("install", false, false)]       // SID без формата SID
    public void TryParseArgs(string mode, bool goodSid, bool expected)
    {
        var args = new[] { "helper-setup", mode, "--sid", goodSid ? Sid : @"S-1\..\x" };
        Assert.Equal(expected, KeyHelperSetupRules.TryParseArgs(args, out var m, out var sid));
        if (expected) { Assert.NotEqual(SetupMode.None, m); Assert.Equal(Sid, sid); }
        else Assert.Equal(SetupMode.None, m);
    }

    [Fact]
    public void TryParseArgs_RejectsSourcePathAndExtraArguments()
    {
        // источника-пути в аргументах нет вовсе (F6: подмена между проверкой и копированием)
        Assert.False(KeyHelperSetupRules.TryParseArgs(new[] { "helper-setup", "install", "--sid", Sid, "--src", Exe }, out _, out _));
        Assert.False(KeyHelperSetupRules.TryParseArgs(new[] { "helper-setup", "uninstall", "--sid", Sid, "--x" }, out _, out _));
        Assert.False(KeyHelperSetupRules.TryParseArgs(new[] { "claude-hook", "install", "--sid", Sid }, out _, out _));
        Assert.False(KeyHelperSetupRules.TryParseArgs(new[] { "helper-setup", "install", "--sid" }, out _, out _));
        Assert.False(KeyHelperSetupRules.TryParseArgs(new[] { "helper-setup", "install", "-sid", Sid }, out _, out _));
    }

    private const int Full = 0x1F01FF, Read = 0x120089, Modify = 0x1301BF, Append = 0x4;

    [Fact]
    public void FolderProtected_OnlyAdminsSystemTrustedInstallerWrite()
    {
        var typical = new[]
        {
            new KeyHelperSetupRules.Ace("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", true, Full),
            new KeyHelperSetupRules.Ace("S-1-5-18", true, Full),
            new KeyHelperSetupRules.Ace("S-1-5-32-544", true, Full),
            new KeyHelperSetupRules.Ace("S-1-5-32-545", true, Read),           // Users — только чтение
            new KeyHelperSetupRules.Ace("S-1-15-2-1", true, Read),             // ALL APPLICATION PACKAGES
            new KeyHelperSetupRules.Ace("S-1-3-0", true, Full, true),          // CREATOR OWNER (только вложенным)
        };
        Assert.True(KeyHelperSetupRules.IsFolderProtected(typical));
    }

    [Theory]
    [InlineData("S-1-5-32-545", Modify, false)]      // Users с записью
    [InlineData("S-1-1-0", Append, false)]           // Everyone: дописывание
    [InlineData("S-1-5-11", Full, false)]            // Authenticated Users
    [InlineData("S-1-5-21-1-2-3-1001", Full, false)] // конкретный пользователь
    [InlineData("S-1-5-32-545", Read, true)]
    public void FolderProtected_OthersWriting_Fails(string sid, int rights, bool expected) =>
        Assert.Equal(expected, KeyHelperSetupRules.IsFolderProtected(new[] { new KeyHelperSetupRules.Ace(sid, true, rights) }));

    [Theory]
    [InlineData(0x10000000)]   // GENERIC_ALL в наследуемом ACE
    [InlineData(0x40000000)]   // GENERIC_WRITE
    [InlineData(0x02000000)]   // MAXIMUM_ALLOWED
    public void FolderProtected_GenericRightsForUsers_AreWriteAccess(int rights) =>
        Assert.False(KeyHelperSetupRules.IsFolderProtected(new[] { new KeyHelperSetupRules.Ace("S-1-5-32-545", true, rights, true) }));

    [Theory]
    [InlineData("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", true)]   // настоящий TrustedInstaller
    [InlineData("S-1-5-80-123456789-1-2-3-4", false)]                                      // любой другой сервис
    [InlineData("S-1-5-80-0", false)]
    public void FolderProtected_OnlyRealTrustedInstaller(string sid, bool expected) =>
        Assert.Equal(expected, KeyHelperSetupRules.IsFolderProtected(new[] { new KeyHelperSetupRules.Ace(sid, true, Full) }));

    [Theory]
    [InlineData("S-1-5-18", true)]
    [InlineData("S-1-5-32-544", true)]
    [InlineData("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", true)]
    [InlineData("S-1-5-21-1-2-3-1001", false)]   // обычный пользователь-владелец неявно может менять права
    [InlineData("S-1-5-32-545", false)]
    [InlineData("S-1-5-80-1-2-3-4-5", false)]
    [InlineData(null, false)]
    public void OwnerTrusted(string? sid, bool expected) => Assert.Equal(expected, KeyHelperSetupRules.IsOwnerTrusted(sid));

    [Fact]
    public void FolderProtected_InheritOnlyWriteStillCounts_AndDenyIsIgnored()
    {
        Assert.False(KeyHelperSetupRules.IsFolderProtected(new[] { new KeyHelperSetupRules.Ace("S-1-5-32-545", true, Modify, true) })); // exe внутри унаследует
        Assert.True(KeyHelperSetupRules.IsFolderProtected(new[] { new KeyHelperSetupRules.Ace("S-1-5-32-545", false, Modify) }));        // запрещающая запись — безопасна
    }
}

public class KeyHelperSetupWiringTests
{
    private static string Src(string rel, [CallerFilePath] string here = "") => File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", rel))).Replace("\r\n", "\n");

    [Fact]
    public void Setup_UsesOnlyProgramFiles_NeverBenchPath_AndKeepsXmlOutOfTemp()
    {
        var s = Src("Services/KeyHelperSetup.cs");
        Assert.DoesNotContain("BenchPathVariable", s);
        Assert.DoesNotContain("DYNAMICISLAND_KEYHELPER_PATH", s);
        Assert.DoesNotContain("ExpectedPath(", s);
        Assert.DoesNotContain("GetTempPath", s);
        Assert.DoesNotContain("SpecialFolder.LocalApplicationData", s);
        Assert.Contains("SpecialFolder.ProgramFiles", s);
        Assert.Contains("Path.Combine(dir, \"task.xml\")", s);                       // XML — в защищённой папке (иначе подмена между записью и чтением)
        Assert.Contains("Path.Combine(Environment.SystemDirectory, \"schtasks.exe\")", s); // системный schtasks, не из PATH
        Assert.Contains("if (WindowsIdentity.GetCurrent().User?.Value != sid) return SetupExit.DifferentAccount;", s);
                Assert.Contains("KeyHelperLocator.SamePath(p.MainModule?.FileName, exePath)", s); // чужие процессы с тем же именем не трогаем
        Assert.Contains("Verb = \"runas\"", s);                                         // согласие в UAC
        Assert.Contains("ex.NativeErrorCode == 1223", s);                               // отказ в UAC — не ошибка
    }

    [Fact]
    public void Worker_Does_Not_Log_And_Takes_Helper_From_Its_Own_Folder()
    {
        var s = Src("Services/KeyHelperSetup.cs");
        var worker = s.Substring(s.IndexOf("public static int RunWorker", StringComparison.Ordinal)); // всё, что выполняется повышенным
        Assert.DoesNotContain("Log.", worker);           // F4: журнал пользовательской папки от администратора — путь к подмене файлов
        Assert.DoesNotContain("--src", s);                // F6: источник — не аргумент
        Assert.Contains("var src = SourcePath();", worker);
        Assert.Contains("private static bool IsProtected(string path)", worker);
        Assert.Contains("if (!IsProtected(dir)) return SetupExit.FolderNotProtected;", worker);
        Assert.Contains("if (!IsProtected(dest)) { TryDelete(dest); return SetupExit.FolderNotProtected; }", worker);
        Assert.Contains("if (KeyHelperSetupRules.IsOwnerTrusted(OwnerOf(path))) return true;", worker); // F5: владелец проверяется
        Assert.Contains("return KeyHelperSetupRules.IsOwnerTrusted(OwnerOf(path)) && KeyHelperSetupRules.IsFolderProtected(ReadAces(path));", worker); // и после смены владельца
    }

    [Fact]
    public void Program_Dispatches_HelperSetup_To_Worker_Only()
    {
        var p = Src("Program.cs");
        Assert.Contains("case \"helper-setup\":\n                    return KeyHelperSetup.RunWorker(args);", p);
        Assert.Contains("TryParseArgs(args, out var mode, out var sid)", Src("Services/KeyHelperSetup.cs"));
    }

    [Fact]
    public void Helper_Does_Not_Install_Itself()
    {
        var h = Src("KeyHelper/Program.cs");
        Assert.DoesNotContain("schtasks", h);
        Assert.DoesNotContain("Program Files", h);
        Assert.DoesNotContain("--install", h);
    }
}


public class PowerShellScriptEncodingTests
{
    // Windows PowerShell 5.1 читает .ps1 без BOM в ANSI: кириллица превращается в мусор и скрипт не разбирается (TV-152: владелец не смог собрать)
    [Fact]
    public void Every_NonAscii_Ps1_Starts_With_Utf8_Bom()
    {
        var root = RepoRoot();
        var bad = new System.Collections.Generic.List<string>();
        int seen = 0;
        foreach (var f in Directory.EnumerateFiles(root, "*.ps1", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, f).Replace('\\', '/');
            if (rel.StartsWith("bin/") || rel.StartsWith("obj/") || rel.Contains("/bin/") || rel.Contains("/obj/") || rel.StartsWith(".git/")) continue;
            seen++;
            var b = File.ReadAllBytes(f);
            bool nonAscii = b.Any(c => c > 127);
            bool bom = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF;
            if (nonAscii && !bom) bad.Add(rel);
        }
        Assert.True(seen >= 3, "скрипты не найдены — тест не проверяет ничего");
        Assert.Empty(bad);
    }

    [Fact]
    public void The_Known_Scripts_Are_Covered()
    {
        var root = RepoRoot();
        foreach (var f in new[] { "publish.ps1", "publish-keyhelper.ps1", "register-package.ps1", "Tests/QaScripts/send-qa-keys.ps1" })
            Assert.True(File.Exists(Path.Combine(root, f)), f);
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
