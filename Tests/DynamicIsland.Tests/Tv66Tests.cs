using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using DynamicIsland.Core;
using DynamicIsland.UI;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-66: полка файлов — только пути, без повторов, исчезнувшие убираются, вытаскивание как FileDrop (Copy).</summary>
public class Tv66Tests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    private static (FileShelf shelf, HashSet<string> disk) Make(params string[] onDisk)
    {
        var disk = new HashSet<string>(onDisk, StringComparer.OrdinalIgnoreCase);
        return (new FileShelf(disk.Contains, r => r.StartsWith("Z", StringComparison.OrdinalIgnoreCase) ? DriveType.Network : DriveType.Fixed), disk);
    }

    [Fact]
    public void Add_RejectsNetworkPaths_WithoutTouchingDisk()
    {
        var asked = new List<string>();
        var s = new FileShelf(p => { asked.Add(p); return true; },
                              r => r.StartsWith("Z", StringComparison.OrdinalIgnoreCase) ? DriveType.Network : DriveType.Fixed);
        Assert.Equal(0, s.Add(new[] { @"\\server\share\a.txt", @"\\?\UNC\server\share\b.txt", "//server/share/c.txt", @"Z:\mapped\d.txt" }));
        Assert.Empty(asked); // до File.Exists не дошли — сеть не дёргаем
        Assert.Equal(1, s.Add(new[] { @"C:\local.txt" }));
        Assert.Equal(new[] { @"C:\local.txt" }, asked);
    }

    [Fact]
    public void IsNetworkPath_DriveTypeFailure_TreatedAsNetwork()
    {
        Assert.True(FileShelf.IsNetworkPath(@"C:\a.txt", _ => throw new IOException()));
        Assert.False(FileShelf.IsNetworkPath(@"C:\a.txt", _ => DriveType.Fixed));
        Assert.False(FileShelf.IsNetworkPath(@"E:\a.txt", _ => DriveType.Removable));
    }

    [Fact]
    public void Add_NewestFirst_NoDuplicates_DuplicateMovesUp()
    {
        var (s, _) = Make(@"C:\a.txt", @"C:\b.txt");
        Assert.Equal(2, s.Add(new[] { @"C:\a.txt", @"C:\b.txt" }));
        Assert.Equal(new[] { @"C:\b.txt", @"C:\a.txt" }, s.Items);
        s.Add(new[] { @"c:\A.TXT" });
        Assert.Equal(2, s.Items.Count);
        Assert.Equal(@"c:\A.TXT", s.Items[0]);
    }

    [Fact]
    public void Add_SkipsMissingRelativeEmptyAndNull()
    {
        var (s, _) = Make(@"C:\a.txt");
        Assert.Equal(0, s.Add(null));
        Assert.Equal(0, s.Add(new[] { "", "  ", "a.txt", @"..\a.txt", @"C:\missing.txt" }));
        Assert.Empty(s.Items);
    }

    [Fact]
    public void Add_CapsAtMax_DropsOldest()
    {
        var files = Enumerable.Range(0, FileShelf.Max + 2).Select(i => $@"C:\f{i}.txt").ToArray();
        var (s, _) = Make(files);
        foreach (var f in files) s.Add(new[] { f });
        Assert.Equal(FileShelf.Max, s.Items.Count);
        Assert.Equal(files[^1], s.Items[0]);
        Assert.DoesNotContain(files[0], s.Items);
    }

    [Fact]
    public void Prune_RemovesVanished_RemoveAndClear()
    {
        var (s, disk) = Make(@"C:\a.txt", @"C:\b.txt", @"C:\c.txt");
        s.Add(new[] { @"C:\a.txt", @"C:\b.txt", @"C:\c.txt" });
        disk.Remove(@"C:\b.txt");
        Assert.Equal(1, s.Prune());
        Assert.DoesNotContain(@"C:\b.txt", s.Items);
        Assert.True(s.Remove(@"C:\A.txt"));
        Assert.False(s.Remove(@"C:\a.txt"));
        s.Clear();
        Assert.Empty(s.Items);
    }

    [Fact]
    public void RealDisk_FileThenDeleted_PrunedWithoutTouchingOthers()
    {
        var dir = Directory.CreateTempSubdirectory("tv66-");
        try
        {
            var f = Path.Combine(dir.FullName, "x.txt");
            File.WriteAllText(f, "1");
            var s = new FileShelf();
            Assert.Equal(2, s.Add(new[] { f, dir.FullName }));
            File.Delete(f);
            Assert.Equal(1, s.Prune());
            Assert.Equal(new[] { dir.FullName }, s.Items);
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData(@"C:\docs\report.pdf", "report.pdf")]
    [InlineData(@"C:\docs\folder\", "folder")]
    [InlineData(@"D:\", @"D:\")]
    public void DisplayName(string path, string expected) => Assert.Equal(expected, FileShelf.DisplayName(path));

    [Fact]
    public void TileText()
    {
        Assert.Equal("Полка", FileShelf.TileText(0));
        Assert.Equal("Полка · 3", FileShelf.TileText(3));
    }

    [Fact]
    public void DragThreshold()
    {
        Assert.False(ShelfDrag.Exceeded(new Point(10, 10), new Point(13, 12), 4, 4));
        Assert.True(ShelfDrag.Exceeded(new Point(10, 10), new Point(14, 10), 4, 4));
        Assert.True(ShelfDrag.Exceeded(new Point(10, 10), new Point(10, 6), 4, 4));
    }

    [Fact]
    public void Pill_AcceptsFileDrop_ShelfIsWired()
    {
        var x = Src("UI", "IslandWindow.xaml");
        Assert.Contains("AllowDrop=\"True\" DragEnter=\"Pill_DragOver\" DragOver=\"Pill_DragOver\" Drop=\"Pill_Drop\"", x);
        Assert.Contains("MouseLeftButtonUp=\"HubShelf_Click\"", x);
        Assert.Contains("x:Name=\"ShelfListLayer\"", x);

        var w = Src("UI", "IslandWindow.xaml.cs");
        Assert.Contains("ShowLayer(ShelfListLayer)", w);
        Assert.Contains("|| layer == ShelfListLayer", w); // список кликабелен
        Assert.Contains("case IslandScreen.Shelf: RefreshShelfList(); break;", w);
        Assert.Contains("UpdateShelfTile();", w);
    }

    [Fact]
    public void Shelf_OnlyPaths_CopyOnly_NoPathsInLog()
    {
        var u = Src("UI", "IslandWindow.Shelf.cs");
        var c = Src("Core", "FileShelf.cs");
        foreach (var s in new[] { u, c })
        {
            Assert.DoesNotContain("File.Copy", s);
            Assert.DoesNotContain("File.Read", s);
            Assert.DoesNotContain("File.Open", s);
            Assert.DoesNotContain("File.Delete", s);
            Assert.DoesNotContain("Process.Start", s);
        }
        Assert.Contains("DragDrop.DoDragDrop(source, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy)", u);
        Assert.DoesNotContain("DragDropEffects.Move", u);
        foreach (var line in u.Split('\n').Where(l => l.Contains("Log.Write")))
            Assert.DoesNotContain("path", line);
    }

    [Fact]
    public void Drop_IgnoresOwnDragOut_AndPrunesOnShow()
    {
        var u = Src("UI", "IslandWindow.Shelf.cs");
        int drop = u.IndexOf("private void Pill_Drop", StringComparison.Ordinal);
        Assert.Contains("if (_shelfDraggingOut) return;", u.Substring(drop, 200));
        int over = u.IndexOf("private void Pill_DragOver", StringComparison.Ordinal);
        Assert.Contains("!_shelfDraggingOut", u.Substring(over, 200));
        int tile = u.IndexOf("private void UpdateShelfTile", StringComparison.Ordinal);
        Assert.Contains("_shelf.Prune();", u.Substring(tile, 200));
        int list = u.IndexOf("private void RefreshShelfList", StringComparison.Ordinal);
        Assert.Contains("_shelf.Prune();", u.Substring(list, 100));
    }
}
