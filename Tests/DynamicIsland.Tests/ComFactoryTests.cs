using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DynamicIsland.Interop;
using Xunit;

namespace DynamicIsland.Tests;

public class ComFactoryTests
{
    private static string Dir(string rel, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", rel));

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumX { [PreserveSig] int EnumAudioEndpoints(int f, int s, out IntPtr d); }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumY { [PreserveSig] int EnumAudioEndpoints(int f, int s, out IntPtr d); }

    [Fact]
    public void Factory_ObjectCastsToInterfacesOfDifferentConsumers()
    {
        // объект фабрики приводится к интерфейсам разных потребителей (у каждого файла свой IMMDeviceEnumerator с тем же IID)
        var o = ComFactory.CreateDeviceEnumerator();
        Assert.NotNull(o);
        Assert.NotNull((IEnumX)o);   // приведение к интерфейсу идёт через QueryInterface, а не по managed-типу
        Assert.NotNull((IEnumY)o);
        Marshal.ReleaseComObject(o);
    }

    [Fact]
    public void NoDuplicateMMDeviceEnumeratorClasses_InInterop()
    {
        var files = Directory.GetFiles(Dir("Interop"), "*.cs");
        foreach (var f in files)
        {
            var s = File.ReadAllText(f);
            Assert.DoesNotContain("class MMDeviceEnumerator", s);
            Assert.DoesNotContain("new MMDeviceEnumerator()", s);
        }
        // единственный путь создания — фабрика
        var users = files.Where(f => File.ReadAllText(f).Contains("IMMDeviceEnumerator)")).ToList();
        Assert.NotEmpty(users);
        foreach (var f in users) Assert.Contains("ComFactory.CreateDeviceEnumerator()", File.ReadAllText(f));
    }
}
