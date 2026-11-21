using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-54ui: плитка нагрузки в хабе и подробный экран монитора.</summary>
public class Tv54uiTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Theory]
    [InlineData(0L, "0 МБ")]
    [InlineData(536870912L, "512 МБ")]
    [InlineData(7405576397L, "6,9 ГБ")]
    [InlineData(-5L, "0 МБ")]
    public void Bytes_RussianUnits(long b, string expected) => Assert.Equal(expected, MonitorView.Bytes(b));

    [Theory]
    [InlineData(0L, "0 Б/с")]
    [InlineData(500L, "500 Б/с")]
    [InlineData(12288L, "12 КБ/с")]
    [InlineData(1363148L, "1,3 МБ/с")]
    [InlineData(-1L, "0 Б/с")]
    public void Rate_PicksUnit(long b, string expected) => Assert.Equal(expected, MonitorView.Rate(b));

    [Fact]
    public void Uptime_DaysHoursMinutes()
    {
        Assert.Equal("5д 22ч", MonitorView.Uptime(TimeSpan.FromHours(5 * 24 + 22.5)));
        Assert.Equal("3ч 10м", MonitorView.Uptime(TimeSpan.FromMinutes(190)));
        Assert.Equal("12м", MonitorView.Uptime(TimeSpan.FromMinutes(12)));
        Assert.Equal("0м", MonitorView.Uptime(TimeSpan.FromSeconds(-5)));
    }

    [Fact]
    public void Percent_ClampsGarbage()
    {
        Assert.Equal("12%", MonitorView.Percent(12.4));
        Assert.Equal("100%", MonitorView.Percent(250));
        Assert.Equal("0%", MonitorView.Percent(-3));
        Assert.Equal("0%", MonitorView.Percent(double.NaN));
    }

    [Fact]
    public void Spark_HighValueIsHigh_SinglePointStillDrawn_Empty()
    {
        var p = MonitorView.Spark(new double[] { 0, 100, 50 });
        Assert.Equal(new[] { (0.0, 100.0), (1.0, 0.0), (2.0, 50.0) }, p.ToArray());
        Assert.Equal(2, MonitorView.Spark(new double[] { 40 }).Count);
        Assert.Empty(MonitorView.Spark(new double[0]));
        Assert.Equal(100.0, MonitorView.Spark(new[] { double.NaN })[0].Y);
    }

    [Fact]
    public void Disk_Line() => Assert.Equal("C: 332 ГБ св. из 465 ГБ", MonitorView.Disk("C:", 356482285568, 499289948160));

    [Fact]
    public void Monitor_RunsOnlyWhileHubOrMonitorVisible_StoppedOtherwise_NoOwnTimer()
    {
        var m = Src("UI", "IslandWindow.Monitor.cs");
        Assert.DoesNotContain("DispatcherTimer", m);
        int a = m.IndexOf("private bool WantMonitor", StringComparison.Ordinal);
        var want = m.Substring(a, 220);
        Assert.Contains("!Dormant", want);
        Assert.Contains("_state == IslandState.Hover", want);
        Assert.Contains("HubLayer", want);
        Assert.Contains("MonitorLayer", want);
        Assert.Contains("_monitor.Stop()", m);
        Assert.Contains("UpdateMonitorRun();", Src("UI", "IslandWindow.xaml.cs"));
        Assert.Contains("_monitor.Dispose();", Src("UI", "IslandWindow.xaml.cs"));
        // снимок из потока пула — только через Dispatcher, и запоздавший после Stop не рисуется
        var upd = m.Substring(m.IndexOf("private void OnMonitorUpdated", StringComparison.Ordinal), 260);
        Assert.Contains("Dispatcher.BeginInvoke", upd);
        Assert.Contains("if (!WantMonitor) return;", upd);
    }

    [Fact]
    public void HubLoadTile_OpensMonitor_AndBackButtonIsPlate()
    {
        var x = Src("UI", "IslandWindow.xaml");
        Assert.Contains("MouseLeftButtonUp=\"HubLoad_Click\"", x);
        Assert.Contains("AutomationProperties.AutomationId=\"MonitorBackButton\"", x);
        Assert.Contains("x:Name=\"HubGpuText\"", x);
        Assert.DoesNotContain("x:Name=\"HubGpuText\" FontSize=\"14\" FontWeight=\"SemiBold\" Visibility=\"Collapsed\"", x);
    }

    [Fact]
    public void Monitor_HubUsesLight_MonitorScreenUsesFull_SwitchedWithoutRestart()
    {
        var m = Src("UI", "IslandWindow.Monitor.cs");
        int a = m.IndexOf("private void UpdateMonitorRun", StringComparison.Ordinal);
        var body = m.Substring(a, 900);
        Assert.Contains("_currentLayer == MonitorLayer ? MonitorDetail.Full : MonitorDetail.Light", body);
        Assert.Contains("_monitor.SetDetail(detail)", body);
        Assert.Contains("_monitor.Start(detail)", body);
        Assert.DoesNotContain("_monitor.Start();", body); // голый Start() = Full: хаб не должен гонять перебор процессов
    }
}
