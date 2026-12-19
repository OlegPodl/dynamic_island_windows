using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>журнал при переполнении не стирается, а сдвигается в log.1.txt и log.2.txt; хранится не больше трёх файлов.</summary>
public class Tv103Tests : System.IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "di-tv103-" + System.Guid.NewGuid().ToString("N"));
    private string P => Path.Combine(_dir, "log.txt");
    public Tv103Tests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    private void Fill(string tag) { File.WriteAllText(P, tag + new string('x', 100)); }

    [Fact]
    public void OverLimit_MovesCurrentToOne_NewLineInFreshLog()
    {
        Fill("A");
        Log.WriteLine(P, "новая\r\n", 50);
        Assert.StartsWith("A", File.ReadAllText(Log.OldPath(P, 1)));
        Assert.Equal("новая\r\n", File.ReadAllText(P));
    }

    [Fact]
    public void UnderLimit_NoRotation()
    {
        File.WriteAllText(P, "A");
        Log.WriteLine(P, "b", 50);
        Assert.False(File.Exists(Log.OldPath(P, 1)));
        Assert.Equal("Ab", File.ReadAllText(P));
    }

    [Fact]
    public void ThreeRotations_KeepOnlyThreeFiles_OldestDropped()
    {
        Fill("A"); Log.WriteLine(P, "1", 50);
        File.AppendAllText(P, new string('y', 100)); // дорастить текущий до лимита
        Log.WriteLine(P, "2", 50);
        File.AppendAllText(P, new string('z', 100));
        Log.WriteLine(P, "3", 50);
        File.AppendAllText(P, new string('w', 100));
        Log.WriteLine(P, "4", 50);
        Assert.False(File.Exists(Log.OldPath(P, 3)));
        Assert.Contains("2", File.ReadAllText(Log.OldPath(P, 2)));   // старейшая из оставшихся
        Assert.DoesNotContain("A", File.ReadAllText(Log.OldPath(P, 2)));
        Assert.Contains("3", File.ReadAllText(Log.OldPath(P, 1)));
        Assert.Equal("4", File.ReadAllText(P));
    }

    [Fact]
    public void LockedOldFile_FallsBackToDelete_LineNotLost()
    {
        Fill("A"); File.WriteAllText(Log.OldPath(P, 1), "old1");
        using var hold = new FileStream(Log.OldPath(P, 1), FileMode.Open, FileAccess.Read, FileShare.None);
        Log.WriteLine(P, "keep\r\n", 50);
        Assert.Equal("keep\r\n", File.ReadAllText(P)); // и текущий не раздувается сверх лимита
    }

    [Fact]
    public void Defaults_StayCompact() { Assert.Equal(2, Log.OldFiles); Assert.Equal(256 * 1024, Log.MaxBytes); }

    [Fact]
    public void Write_UsesRotation_NotDelete()
    {
        var src = File.ReadAllText(RepoFile("Core/Log.cs"));
        Assert.Contains("Rotate(path);", src);
        Assert.DoesNotContain("info.Delete();", src);
    }

    [Fact]
    public void LogOpener_ExistsAndOpensLogPath()
    {
        var src = File.ReadAllText(RepoFile("Interop/LogOpener.cs"));
        Assert.Contains("Log.FilePath", src);
        Assert.Contains("UseShellExecute = true", src);
    }
}
