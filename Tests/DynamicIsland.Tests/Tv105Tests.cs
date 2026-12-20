using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-105: заголовок и тело уведомления не попадают в журнал.</summary>
public class Tv105Tests
{
    private static string Src([CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "UI", "IslandWindow.xaml.cs")));

    [Fact]
    public void ShowNext_LogsOnlyCleanedAppName()
    {
        var cs = Src();
        Assert.Contains("Log.Write($\"show '{SafeText.Clean(item.AppName, SafeText.MaxAppName)}'\");", cs);
        foreach (var line in cs.Split('\n').Where(l => l.Contains("Log.Write")))
        {
            Assert.DoesNotContain(".Title", line);
            Assert.DoesNotContain(".Message", line.Replace("ex.Message", ""));
        }
    }
}
