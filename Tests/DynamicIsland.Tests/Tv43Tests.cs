using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv43Tests
{
    private static string Src(params string[] parts) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(parts.Prepend(Root()).ToArray())));
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static byte[] Report(byte id, byte battery, int len = 78)
    {
        var r = new byte[len];
        r[0] = id;
        if (len > Ds4Battery.BatteryByteIndex) r[Ds4Battery.BatteryByteIndex] = battery;
        return r;
    }

    [Theory]
    [InlineData(0x08, 100, false)]   // от батареи: уровень 8 = 100%
    [InlineData(0x04, 50, false)]
    [InlineData(0x00, 0, false)]
    [InlineData(0x1B, 100, true)]    // кабель (бит 4) + уровень 11 = 100%
    [InlineData(0x15, 45, true)]     // кабель, уровень 5 из 11
    [InlineData(0x0F, 100, false)]   // уровень выше 8 от батареи — клампим к 100
    public void Battery_ParsedFromExtendedReport(byte b, int percent, bool charging)
    {
        Assert.True(Ds4Battery.TryParse(Report(0x11, b), out var p, out var c));
        Assert.Equal(percent, p);
        Assert.Equal(charging, c);
    }

    [Fact] // позиция байта заряда задана литералом (по описанию отчёта 0x11), а не той же константой
    public void Battery_IsAtByte32_OfReport0x11()
    {
        var r = new byte[78];
        r[0] = 0x11; r[31] = 0x00; r[32] = 0x04; r[33] = 0x08;
        Assert.True(Ds4Battery.TryParse(r, out var p, out _));
        Assert.Equal(50, p);
    }

    [Fact]
    public void BasicReport_AndShortOrEmpty_AreRejected()
    {
        Assert.False(Ds4Battery.TryParse(Report(0x01, 0x08), out _, out _));          // короткий отчёт 0x01 заряда не содержит
        Assert.False(Ds4Battery.TryParse(Report(0x11, 0x08, 32), out _, out _));       // короче байта заряда
        Assert.False(Ds4Battery.TryParse(ReadOnlySpan<byte>.Empty, out _, out _));
    }

    [Theory]
    [InlineData(0x054C, 0x09CC, true)]
    [InlineData(0x054C, 0x05C4, true)]
    [InlineData(0x054C, 0x0BA0, true)]
    [InlineData(0x054C, 0x0CE6, false)]   // DualSense — другой формат, не трогаем
    [InlineData(0x045E, 0x09CC, false)]   // чужой производитель
    public void Ds4_Recognised(int vid, int pid, bool expected) => Assert.Equal(expected, Ds4Battery.IsDs4((ushort)vid, (ushort)pid));

    [Theory]
    [InlineData("Wireless Controller", true)]
    [InlineData(" wireless controller ", true)]
    [InlineData("DUALSHOCK 4 Wireless Controller", true)]
    [InlineData("Станция Мини new", false)]
    [InlineData(null, false)]
    public void Name_LooksLikeDs4(string? name, bool expected) => Assert.Equal(expected, Ds4Battery.LooksLikeDs4(name));

    [Fact] // wiring: по HID геймпаду только читаем — никаких SetOutputReport/WriteFile (лампочка, вибрация)
    public void Hid_NeverWritesToController()
    {
        var hid = Src("Interop", "Ds4Hid.cs");
        Assert.DoesNotContain("WriteFile", hid);
        Assert.DoesNotContain("HidD_SetOutputReport", hid);
        Assert.DoesNotContain("HidD_SetFeature", hid);
        Assert.Contains("HidD_GetFeature", hid);
    }

    [Fact] // wiring: таймер живёт только пока геймпад подключён; интервал не короче минуты
    public void Poller_TimerOnlyWhileTracked_AndSlow()
    {
        var poller = Src("Services", "Ds4BatteryPoller.cs");
        Assert.Contains("_timer?.Stop();", poller);
        Assert.Contains("TimeSpan.FromMinutes(5)", poller);
        Assert.Contains("Ds4Battery.LooksLikeDs4(name)", Src("Services", "BtBatteryService.cs"));
        Assert.False(new AppSettings().GamepadBatteryEnabled); // по умолчанию выкл: чтение меняет режим геймпада
    }

    [Theory] // размер буфера детали интерфейса: нулевой/мусорный/без ошибки 122 — пропускаем (порча кучи при гонке с отключением)
    [InlineData(0, 122, false)]
    [InlineData(7, 122, false)]
    [InlineData(100, 0, false)]
    [InlineData(100, 5, false)]
    [InlineData(100000, 122, false)]
    [InlineData(8, 122, true)]
    [InlineData(300, 122, true)]
    public void DetailSize_Guard(int req, int err, bool expected) =>
        Assert.Equal(expected, DynamicIsland.Interop.Ds4Hid.IsValidDetailSize(req, err));

    [Fact] // wiring: проверка размера стоит ДО выделения буфера; открытие только на чтение
    public void Hid_ChecksSizeBeforeAlloc_AndOpensReadOnly()
    {
        var hid = Src("Interop", "Ds4Hid.cs");
        int guard = hid.IndexOf("IsValidDetailSize(req", StringComparison.Ordinal);
        Assert.True(guard >= 0, "проверка размера удалена");
        Assert.True(guard < hid.IndexOf("Marshal.AllocHGlobal(req)", StringComparison.Ordinal));
        Assert.DoesNotContain("GENERIC_WRITE", hid);
        Assert.Contains("CreateFile(path, GENERIC_READ, SHARE_RW", hid); // первое открытие — только чтение
    }

    [Fact] // путь HID-интерфейса: DS4 по VID/PID в строке пути
    public void HidPath_Filter()
    {
        Assert.True(DynamicIsland.Interop.Ds4Hid.PathIsDs4(@"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0002054c_pid&09cc#8&9387432&2&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"));
        Assert.True(DynamicIsland.Interop.Ds4Hid.PathIsDs4(@"\\?\hid#vid_054c&pid_05c4#6&1&0&0000#{...}"));
        Assert.False(DynamicIsland.Interop.Ds4Hid.PathIsDs4(@"\\?\hid#vid_045e&pid_02ea#6&1&0&0000#{...}"));
        Assert.False(DynamicIsland.Interop.Ds4Hid.PathIsDs4(@"\\?\hid#vid_054c&pid_0ce6#6&1&0&0000#{...}"));
    }
}
