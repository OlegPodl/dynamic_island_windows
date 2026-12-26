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
    [InlineData("install", true, "--src", true)]
    [InlineData("uninstall", true, null, true)]
    [InlineData("install", true, null, false)]           // install без --src
    [InlineData("uninstall", true, "--src", false)]      // у uninstall источника нет
    [InlineData("reinstall", true, null, false)]
    [InlineData("install", false, "--src", false)]       // SID без формата SID
    public void TryParseArgs(string mode, bool goodSid, string? srcFlag, bool expected)
    {
        var list = new System.Collections.Generic.List<string> { "helper-setup", mode, "--sid", goodSid ? Sid : @"S-1\..\x" };
        if (srcFlag != null) { list.Add(srcFlag); list.Add(@"C:\build\" + KeyHelperProtocol.HelperExeName); }
        Assert.Equal(expected, KeyHelperSetupRules.TryParseArgs(list.ToArray(), out var m, out var sid, out var src));
        if (expected) { Assert.NotEqual(SetupMode.None, m); Assert.Equal(Sid, sid); }
        else Assert.Equal(SetupMode.None, m);
    }

    [Theory]
    [InlineData(@"C:\evil.exe")]                      // не файл помощника
    [InlineData(@"relative\" + KeyHelperProtocol.HelperExeName)]
    public void TryParseArgs_RejectsWrongSource(string src) =>
        Assert.False(KeyHelperSetupRules.TryParseArgs(new[] { "helper-setup", "install", "--sid", Sid, "--src", src }, out _, out _, out _));

    [Fact]
    public void TryParseArgs_RejectsExtraArguments()
    {
        Assert.False(KeyHelperSetupRules.TryParseArgs(new[] { "helper-setup", "uninstall", "--sid", Sid, "--src", Exe }, out _, out _, out _));
        Assert.False(KeyHelperSetupRules.TryParseArgs(new[] { "helper-setup", "install", "--sid", Sid, "--src", Exe, "--x" }, out _, out _, out _));
        Assert.False(KeyHelperSetupRules.TryParseArgs(new[] { "claude-hook", "install", "--sid", Sid }, out _, out _, out _));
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
        Assert.Contains("if (!KeyHelperSetupRules.IsFolderProtected(ReadAces(dir))) return SetupExit.FolderNotProtected;", s);
        Assert.Contains("if (!KeyHelperSetupRules.IsFolderProtected(ReadAces(dest))) { TryDelete(dest); return SetupExit.FolderNotProtected; }", s);
        Assert.Contains("KeyHelperLocator.SamePath(p.MainModule?.FileName, exePath)", s); // чужие процессы с тем же именем не трогаем
        Assert.Contains("Verb = \"runas\"", s);                                         // согласие в UAC
        Assert.Contains("ex.NativeErrorCode == 1223", s);                               // отказ в UAC — не ошибка
    }

    [Fact]
    public void Program_Dispatches_HelperSetup_To_Worker_Only()
    {
        var p = Src("Program.cs");
        Assert.Contains("case \"helper-setup\":\n                    return KeyHelperSetup.RunWorker(args);", p);
        Assert.Contains("TryParseArgs(args, out var mode, out var sid, out var src)", Src("Services/KeyHelperSetup.cs"));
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
