using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-28ui: быстрый запуск запускает команду только по клику в окне настроек.</summary>
public class Tv28uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string[] SourceFiles() =>
        Directory.EnumerateFiles(Root(), "*.cs", SearchOption.AllDirectories)
            .Where(f =>
            {
                var rel = Path.GetRelativePath(Root(), f).Replace('\\', '/');
                return !rel.StartsWith("Tests/") && !rel.StartsWith("bin/") && !rel.StartsWith("obj/");
            }).ToArray();

    [Fact]
    public void Run_IsCalledOnlyFromSettingsWindowClickHandler()
    {
        var callers = SourceFiles()
            .Where(f => File.ReadAllText(f).Contains("CommandLauncher.Run(", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(Root(), f).Replace('\\', '/'))
            .ToList();
        // Настройки (кнопка команды) и хаб пилюли (клик по строке списка, TV-52) — оба только из клика пользователя
        Assert.Equal(new[] { "UI/IslandWindow.Hub.cs", "UI/SettingsWindow.xaml.cs" }, callers.Where(c => c != "Services/CommandLauncher.cs").OrderBy(c => c));
        var hub = File.ReadAllText(Path.Combine(Root(), "UI", "IslandWindow.Hub.cs"));
        Assert.True(hub.IndexOf("MouseLeftButtonUp +=", StringComparison.Ordinal) is var h && h > 0 && hub.IndexOf("CommandLauncher.Run(", StringComparison.Ordinal) > h,
            "в хабе Run — только внутри обработчика клика по строке");
        Assert.Equal(hub.IndexOf("CommandLauncher.Run(", StringComparison.Ordinal), hub.LastIndexOf("CommandLauncher.Run(", StringComparison.Ordinal));

        var cs = File.ReadAllText(Path.Combine(Root(), "UI", "SettingsWindow.xaml.cs"));
        int click = cs.IndexOf("private void CommandButton_Click", StringComparison.Ordinal);
        int call = cs.IndexOf("CommandLauncher.Run(", StringComparison.Ordinal);
        Assert.True(click > 0 && call > click, "Run должен быть внутри обработчика клика");
        Assert.Equal(call, cs.LastIndexOf("CommandLauncher.Run(", StringComparison.Ordinal));
    }

    [Fact]
    public void Palette_HasNoTimersAndNoFreeTextInput()
    {
        var cs = File.ReadAllText(Path.Combine(Root(), "UI", "SettingsWindow.xaml.cs"));
        int a = cs.IndexOf("// ---------- быстрый запуск", StringComparison.Ordinal);
        int b = cs.IndexOf("// ---------- Pomodoro", StringComparison.Ordinal);
        var block = cs.Substring(a, b - a);
        Assert.DoesNotContain("DispatcherTimer", block);
        Assert.DoesNotContain("Timer", block);
        Assert.DoesNotContain("TextBox", block); // произвольной строки нет — только кнопки из списка
        Assert.Contains("Tag: string id", block);
    }
}
