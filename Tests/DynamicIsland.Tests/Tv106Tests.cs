using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Журнал Claude-событий: тип и длина, без текста сообщения и сырого события.</summary>
public class Tv106Tests
{
    private static string Source([CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "Services", "ClaudeStatusService.cs")));

    [Fact]
    public void NotificationLine_TypeAndLengthOnly()
    {
        Assert.Equal("claude notification: type='idle_prompt' length 11", ClaudeStatusService.NotificationLine("idle_prompt", "секрет 1234"));
        var line = ClaudeStatusService.NotificationLine("a\r\nb\u202E" + new string('t', 200), "");
        Assert.Equal("claude notification: type='ab" + new string('t', 62) + "' length 0", line);
    }

    [Fact]
    public void BadEventLine_KindAndLengthOnly()
    {
        using var doc = JsonDocument.Parse("\"секрет 1234\"");
        Assert.Equal("claude: bad event (String), length 11", ClaudeStatusService.BadEventLine(doc.RootElement));
    }

    [Fact]
    public void Service_LogsOnlyThroughSafeLines()
    {
        var src = Source();
        Assert.Contains("Log.Write(BadEventLine(ev));", src);
        Assert.Contains("Log.Write(NotificationLine(type, message));", src);
        Assert.Contains("{SafeText.Clean(session, 8)}: {SafeText.Clean(name, MaxLoggedType)} ->", src);
        Assert.Equal(3, src.Split("Log.Write(").Length - 1); // новая строка журнала — только через этот тест
    }
}
