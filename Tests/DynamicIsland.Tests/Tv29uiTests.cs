using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Services;
using DynamicIsland.UI;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-29ui: statusLine ставится только кнопкой; лимит на пилюле — без опроса, по событию и вместе с часами.</summary>
public class Tv29uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root() }.Concat(parts).ToArray()));

    [Fact]
    public void InstallStatusLine_IsCalledOnlyFromSettingsButton()
    {
        var callers = Directory.EnumerateFiles(Root(), "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Root(), f).Replace('\\', '/'))
            .Where(r => !r.StartsWith("Tests/") && !r.StartsWith("bin/") && !r.StartsWith("obj/"))
            .Where(r => File.ReadAllText(Path.Combine(Root(), r)).Contains("InstallStatusLine(", StringComparison.Ordinal))
            .Where(r => r != "Services/ClaudeHooksInstaller.cs")
            .ToList();
        Assert.Equal(new[] { "UI/SettingsWindow.xaml.cs" }, callers);

        var cs = Src("UI", "SettingsWindow.xaml.cs");
        int click = cs.IndexOf("private void StatusLine_Click", StringComparison.Ordinal);
        Assert.True(click > 0 && cs.IndexOf("InstallStatusLine(", StringComparison.Ordinal) > click);
    }

    [Fact]
    public void Messages_CoverEveryInstallerResult()
    {
        var all = new[] { ClaudeHooksInstaller.Ok, ClaudeHooksInstaller.HasOtherStatusLine, ClaudeHooksInstaller.InvalidSettings, ClaudeHooksInstaller.Failed }
            .Select(SettingsWindow.StatusLineMessage).ToList();
        Assert.Equal(4, all.Distinct().Count());
        Assert.All(all, m => Assert.False(string.IsNullOrWhiteSpace(m)));
    }

    [Fact]
    public void Pill_UsageViaEventAndClock_NoOwnTimerAndNoZeroForMissing()
    {
        var cs = Src("UI", "IslandWindow.xaml.cs");
        Assert.Contains("App.UsageChanged += OnUsageChanged;", cs);
        Assert.Contains("App.UsageChanged -= OnUsageChanged;", cs);
        Assert.Contains("Dispatcher.BeginInvoke(new Action(UpdateUsage))", cs);
        Assert.Contains("App.Usage?.Fresh(DateTimeOffset.UtcNow)", cs);
        Assert.Contains("u == null ? \"нет данных\" : UsageLimits.FormatLine(u)", cs); // нет данных — словами, не 0%

        int a = cs.IndexOf("private void UpdateUsage()", StringComparison.Ordinal);
        int b = cs.IndexOf("private void OnUsageChanged", StringComparison.Ordinal);
        var body = cs.Substring(a, b - a);
        Assert.DoesNotContain("Timer", body);
        Assert.Contains("catch (Exception ex)", body);
    }
}
