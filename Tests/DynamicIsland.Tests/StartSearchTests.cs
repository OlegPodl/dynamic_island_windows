using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class StartSearchTests
{
    private static StartApp A(string n, string id = "id") => new(n, id);

    [Theory]
    [InlineData("Notepad", "notepad", 100)]
    [InlineData("Notepad++", "note", 90)]
    [InlineData("Visual Studio Code", "studio", 70)]
    [InlineData("Microsoft Edge", "soft", 50)]
    [InlineData("Visual Studio Code", "code studio", 40)]
    [InlineData("Visual Studio Code", "vsc", 30)]
    [InlineData("Notepad", "xyz", 0)]
    [InlineData("Notepad", "", 0)]
    [InlineData("Notepad", "   ", 0)]
    [InlineData("", "a", 0)]
    public void Score(string name, string query, int expected) => Assert.Equal(expected, StartSearch.Score(name, query));

    [Fact] public void Score_IgnoresCase_AndInvisibleChars() => Assert.Equal(100, StartSearch.Score("NOTEPAD", "note\u200Bpad"));

    [Fact]
    public void Rank_OrdersByScoreThenName_AndLimits()
    {
        var apps = new[] { A("Edge Notes"), A("Notepad"), A("Note"), A("Annotate"), A("Zed") };
        var r = StartSearch.Rank(apps, "note", 3);
        Assert.Equal(new[] { "Note", "Notepad", "Edge Notes" }, r.Select(a => a.Name));
    }

    [Fact] public void Rank_EmptyQuery_IsEmpty() => Assert.Empty(StartSearch.Rank(new[] { A("Notepad") }, "  ", 5));
    [Fact] public void Rank_ZeroMax_IsEmpty() => Assert.Empty(StartSearch.Rank(new[] { A("Notepad") }, "note", 0));

    [Fact]
    public void FileQuery_BuildsNameFilter_PerWord()
        => Assert.Equal("System.FileName:~=\"my\" AND System.FileName:~=\"report\"", StartSearch.FileQuery("my report"));

    [Theory]
    [InlineData("a\" OR System.Kind:=program")]
    [InlineData("*:*")]
    [InlineData("x) OR (y")]
    public void FileQuery_StripsQueryLanguage(string text)
    {
        var q = StartSearch.FileQuery(text);
        if (q == null) return; // всё вырезано — искать нечего
        // кавычки в запросе только те, что мы сами ставим вокруг слова; знаков языка запросов внутри слов нет
        foreach (var part in q.Split(" AND "))
        {
            var word = part.Substring(part.IndexOf('"') + 1).TrimEnd('"');
            Assert.DoesNotContain("\"", word);
            Assert.DoesNotContain(":", word);
            Assert.DoesNotContain("*", word);
            Assert.DoesNotContain("(", word);
            Assert.DoesNotContain(")", word);
        }
    }

    [Fact] public void FileQuery_Nothing_IsNull() { Assert.Null(StartSearch.FileQuery(null)); Assert.Null(StartSearch.FileQuery("\"*:()")); }
    [Fact] public void FileQuery_LimitsWords() => Assert.Equal(StartSearch.MaxWords, StartSearch.FileQuery("a1 b2 c3 d4 e5 f6 g7 h8")!.Split(" AND ").Length);

    [Theory]
    [InlineData(@"C:\Users\u\Documents\a.docx", true)]
    [InlineData(@"C:\Users\u\AppData\Local\x.dat", false)]
    [InlineData(@"C:\Users\u\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\a.lnk", false)]
    [InlineData(@"C:\Users\u\proj\node_modules\x\i.js", false)]
    [InlineData("", false)]
    public void IsUsefulFile(string path, bool expected) => Assert.Equal(expected, StartSearch.IsUsefulFile(path));

    [Theory]
    [InlineData("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", true)]
    [InlineData(@"C:\Program Files\App\app.exe", true)]
    [InlineData("a\" /c calc", false)]
    [InlineData("a\r\nb", false)]
    [InlineData("a\u202Eb", false)]
    [InlineData("", false)]
    public void IsLaunchableId(string id, bool expected) => Assert.Equal(expected, StartSearch.IsLaunchableId(id));

    [Fact] public void IsLaunchableId_RejectsTooLong() => Assert.False(StartSearch.IsLaunchableId(new string('a', StartSearch.MaxId + 1)));
    [Fact] public void LaunchArgument_QuotedAppsFolder() => Assert.Equal("\"shell:AppsFolder\\Calc!App\"", StartSearch.LaunchArgument("Calc!App"));
    [Fact] public void LaunchArgument_BadId_Null() => Assert.Null(StartSearch.LaunchArgument("a\" b"));

    [Theory]
    [InlineData(@"C:\x\a.docx", true)]
    [InlineData(@"C:\x\a.PDF", true)]
    [InlineData(@"C:\x\a.png", true)]
    [InlineData(@"C:\x\a.mp3", true)]
    [InlineData(@"C:\x\setup.exe", false)]
    [InlineData(@"C:\x\run.ps1", false)]
    [InlineData(@"C:\x\a.lnk", false)]
    [InlineData(@"C:\x\a.msc", false)]
    [InlineData(@"C:\x\a.appref-ms", false)]
    [InlineData(@"C:\x\a.chm", false)]
    [InlineData(@"C:\x\a.settingcontent-ms", false)]
    [InlineData(@"C:\x\a.diagcab", false)]
    [InlineData(@"C:\x\a.iso", false)]
    [InlineData(@"C:\x\a.vhdx", false)]
    [InlineData(@"C:\x\a.doc", false)]
    [InlineData(@"C:\x\a.xls", false)]
    [InlineData(@"C:\x\a.ppt", false)]
    [InlineData(@"C:\x\a.docm", false)]
    [InlineData(@"C:\x\a.xlsm", false)]
    [InlineData(@"C:\x\a.py", false)]
    [InlineData(@"C:\x\noext", false)]
    [InlineData(@"C:\x\a.docx.exe", false)]
    [InlineData("", false)]
    public void IsSafeToOpen(string path, bool expected) => Assert.Equal(expected, StartSearch.IsSafeToOpen(path));

    [Fact]
    public void OpenFile_GatesUnsafeTypes_ThroughIsSafeToOpen()
    {
        var src = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "Services", "StartService.cs")));
        Assert.Contains("if (!file.IsFolder && !StartSearch.IsSafeToOpen(file.Path))", src);
    }

    [Fact]
    public void Service_UsesFullExplorerPath_NotBareName()
    {
        var src = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "Services", "StartService.cs")));
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(src, "explorer\\.exe").Count); // только в Path.Combine(Windows, ...)
        Assert.Contains("SpecialFolder.Windows", src);
    }

    [Fact]
    public void Service_Launch_RejectsAppNotInList()
    {
        using var s = new StartService();
        Assert.False(s.Launch(new StartApp("Evil", "calc.exe")));
    }

    [Fact]
    public void Service_OpenFile_RejectsPathNotFromLastSearch()
    {
        using var s = new StartService();
        Assert.False(s.OpenFile(new StartFile("a.txt", @"C:\Windows\notepad.exe", false)));
    }

    [Fact]
    public void Defaults_StartHotkey_IsValid_AndDistinct()
    {
        var g = HotkeyGesture.Parse(new AppSettings().StartHotkey);
        Assert.NotNull(g);
        Assert.NotEqual(HotkeyGesture.Default, g);
        Assert.NotEqual(HotkeyGesture.ScreenTextDefault, g);
        Assert.NotEqual(HotkeyGesture.MicMuteDefault, g);
        Assert.NotEqual(GlobalHotkey.ToggleId, GlobalHotkey.StartId);
    }

    [Fact]
    public void AppsFolder_Enumerate_OnSta_ReturnsLaunchableIds()
    {
        System.Collections.Generic.List<StartApp>? apps = null; Exception? err = null;
        var t = new Thread(() => { try { apps = AppsFolder.Enumerate(); } catch (Exception e) { err = e; } });
        t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
        Assert.Null(err);
        Assert.All(apps!, a => { Assert.True(StartSearch.IsLaunchableId(a.Id)); Assert.NotEmpty(a.Name); });
        Assert.Equal(apps!.Count, apps.Select(a => a.Id.ToLowerInvariant()).Distinct().Count());
    }

    [Fact]
    public void AppsFolder_FiltersIdsThroughIsLaunchableId()
    {
        var src = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "Interop", "AppsFolder.cs")));
        Assert.Contains("!StartSearch.IsLaunchableId(id)", src);
    }

    private static string Here([CallerFilePath] string p = "") => p;
}
