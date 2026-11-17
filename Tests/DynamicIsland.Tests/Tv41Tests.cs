using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv41Tests
{
    private static readonly DateTimeOffset T = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);
    private static string Src(params string[] parts) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(parts.Prepend(Root()).ToArray())));
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    [Fact]
    public void Add_NewestFirst_AndTrimsToSize()
    {
        var h = new ClipboardHistory(3);
        foreach (var s in new[] { "a", "b", "c", "d" }) h.Add(s, T);
        Assert.Equal(new[] { "d", "c", "b" }, h.Items.Select(e => e.Text).ToArray());
    }

    [Fact]
    public void Add_DuplicateMovesToTop_NoCopies()
    {
        var h = new ClipboardHistory(5);
        h.Add("a", T); h.Add("b", T); h.Add("c", T);
        Assert.True(h.Add("a", T));
        Assert.Equal(new[] { "a", "c", "b" }, h.Items.Select(e => e.Text).ToArray());
        Assert.False(h.Add("a", T)); // уже наверху — не изменение
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \r\n\t ")]
    public void Add_IgnoresEmpty(string? text) => Assert.False(new ClipboardHistory().Add(text, T));

    [Fact]
    public void Add_TruncatesHugeText()
    {
        var h = new ClipboardHistory();
        h.Add(new string('x', ClipboardHistory.MaxTextLength + 500), T);
        Assert.Equal(ClipboardHistory.MaxTextLength, h.Items[0].Text.Length);
    }

    [Fact]
    public void Size_IsClamped_AndResizeDropsOldest()
    {
        Assert.Equal(1, new ClipboardHistory(0).Size);
        Assert.Equal(ClipboardHistory.MaxSize, new ClipboardHistory(999).Size);
        var h = new ClipboardHistory(5);
        foreach (var s in new[] { "a", "b", "c", "d" }) h.Add(s, T);
        h.Resize(2);
        Assert.Equal(new[] { "d", "c" }, h.Items.Select(e => e.Text).ToArray());
    }

    [Fact]
    public void RemoveAndClear_Work()
    {
        var h = new ClipboardHistory();
        h.Add("a", T); h.Add("b", T);
        var id = h.Items[1].Id;
        Assert.True(h.Remove(id));
        Assert.False(h.Remove(id));
        Assert.Single(h.Items);
        h.Clear();
        Assert.Empty(h.Items);
    }

    [Fact]
    public void Preview_CollapsesWhitespaceAndCuts()
    {
        Assert.Equal("one two three", ClipboardHistory.Preview("  one\r\n\ttwo   three \n"));
        var p = ClipboardHistory.Preview(new string('я', 200));
        Assert.Equal(80, p.Length);
        Assert.EndsWith("…", p);
    }

    [Theory]
    [InlineData(false, null, true)]   // обычная копия
    [InlineData(false, 1, true)]      // явно разрешено
    [InlineData(true, null, false)]   // ExcludeClipboardContentFromMonitorProcessing — менеджер паролей
    [InlineData(false, 0, false)]     // CanIncludeInClipboardHistory = 0
    [InlineData(true, 1, false)]
    public void ShouldCapture_HonoursPrivacyFormats(bool exclude, int? can, bool expected) =>
        Assert.Equal(expected, ClipboardHistory.ShouldCapture(exclude, can));

    [Fact] // wiring: содержимое не уходит в журнал и на диск, чтение только по снятию флагов приватности
    public void Service_NeverLogsOrPersistsText()
    {
        var svc = Src("Services", "ClipboardHistoryService.cs");
        Assert.DoesNotContain("File.", svc);
        Assert.DoesNotContain("Log.Write($\"clipboard read failed: {ex.Message}", svc);
        Assert.DoesNotContain("text}", svc);
        var native = Src("Interop", "ClipboardNative.cs");
        Assert.Contains("ClipboardHistory.ShouldCapture(exclude, canInclude)", native);
    }

    [Fact] // wiring: запись в буфер (Copy) вызывается только из ядра по клику — не из API, уведомлений, хуков
    public void Copy_IsNotReachableFromApiOrNotifications()
    {
        foreach (var f in new[] { "LocalApi.cs", "NotificationService.cs", "CommandLauncher.cs", "ClaudeStatusService.cs" })
            Assert.DoesNotContain("ClipHistory", Src("Services", f));
        Assert.DoesNotContain("ClipHistory", Src("App.xaml.cs").Split("HandleApiMessage")[^1]);
    }

    [Fact] // блок без завершающего нуля (чужая копия): длина по размеру блока, лишнего не берём
    public void TextFromBlock_CutsAtZero_AndWorksWithoutTerminator()
    {
        Assert.Equal("abc", ClipboardHistory.TextFromBlock("abc".ToCharArray()));          // нуля нет вообще
        Assert.Equal("abc", ClipboardHistory.TextFromBlock("abc\0xyz\0".ToCharArray()));    // хвост после нуля отброшен
        Assert.Equal("", ClipboardHistory.TextFromBlock("\0abc".ToCharArray()));
    }

    [Fact] // wiring: чтение ограничено размером блока, небезопасный PtrToStringUni(p) без длины не возвращается
    public void Native_ReadsBoundedBlock_AndSkipsViewerIgnore()
    {
        var native = Src("Interop", "ClipboardNative.cs");
        Assert.DoesNotContain("PtrToStringUni", native);
        Assert.Contains("size / sizeof(char)", native);
        Assert.Contains("Clipboard Viewer Ignore", string.Join("|", ClipboardHistory.ExcludeFormatNames));
        Assert.Contains("ExcludeClipboardContentFromMonitorProcessing", string.Join("|", ClipboardHistory.ExcludeFormatNames));
        Assert.Contains("ClipboardHistory.ExcludeFormatNames", native);
    }

    [Fact]
    public void Settings_Defaults()
    {
        var s = new AppSettings();
        Assert.True(s.ClipboardHistoryEnabled);
        Assert.Equal(10, s.ClipboardHistorySize);
    }
}
