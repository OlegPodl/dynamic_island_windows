using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// плитка нагрузки в хабе (CPU/RAM/GPU %) и подробный экран монитора.
// Сервис опрашивает систему ТОЛЬКО между Start() и Stop(): запускаем, пока виден хаб или экран монитора и пилюля не спит,
// иначе останавливаем (ноль работы). Updated приходит из потока пула — в UI через Dispatcher.
public partial class IslandWindow
{
    private readonly SystemMonitorService _monitor = new();
    private SystemSnapshot? _lastSnap;
    private bool _monTopMem;

    private void AttachMonitor() => _monitor.Updated += OnMonitorUpdated;

    private void DetachMonitor() => _monitor.Updated -= OnMonitorUpdated;

    private bool WantMonitor => !Dormant && _state == IslandState.Hover && (_currentLayer == HubLayer || _currentLayer == MonitorLayer);

    private void UpdateMonitorRun()
    {
        try
        {
            if (WantMonitor)
            {
                // Хабу нужны только CPU/RAM/GPU — лёгкий режим (без перебора процессов, дисков, сети); полный — только на экране монитора
                var detail = _currentLayer == MonitorLayer ? MonitorDetail.Full : MonitorDetail.Light;
                if (_monitor.IsRunning) _monitor.SetDetail(detail);
                else _monitor.Start(detail);
            }
            else { _monitor.Stop(); _lastSnap = null; }
        }
        catch (Exception ex) { Log.Write($"monitor run failed: {ex.GetType().Name}"); }
    }

    private void OnMonitorUpdated(SystemSnapshot snap) =>
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!WantMonitor) return; // сервис уже остановлен: запоздавший снимок не рисуем
            _lastSnap = snap;
            try { ApplyMonitor(snap); }
            catch (Exception ex) { Log.Write($"monitor apply failed: {ex.GetType().Name}"); }
        }));

    private int _hubCpuRing = -1, _hubGpuRing = -1;

    /// <summary>Дуга кольца 38×38 (радиус 16 при толщине 3,5): перерисовка только при смене целого процента.</summary>
    private static void SetRing(System.Windows.Shapes.Path arc, double percent, ref int last)
    {
        int p = (int)Math.Round(double.IsNaN(percent) ? 0 : Math.Clamp(percent, 0, 100));
        if (p == last) return;
        last = p;
        const double c = 19, r = 16;
        var (ex, ey, large, full, empty) = MonitorView.RingArc(p, c, c, r);
        if (empty) { arc.Data = Geometry.Empty; return; }
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            if (full)
            {
                ctx.BeginFigure(new Point(c, c - r), false, false);
                ctx.ArcTo(new Point(c, c + r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                ctx.ArcTo(new Point(c, c - r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            }
            else
            {
                ctx.BeginFigure(new Point(c, c - r), false, false);
                ctx.ArcTo(new Point(ex, ey), new Size(r, r), 0, large, SweepDirection.Clockwise, true, false);
            }
        }
        g.Freeze();
        arc.Data = g;
    }

    private void ApplyMonitor(SystemSnapshot s)
    {
        if (_currentLayer == HubLayer)
        {
            HubCpuText.Text = MonitorView.Percent(s.Cpu);
            _hubRam = (s.RamUsedBytes, s.RamTotalBytes); ApplyHubRamText();
            HubCpuSub.Text = MonitorView.HubCpuLine(s.CpuMhz);
            HubGpuText.Text = MonitorView.Percent(s.Gpu);
            SetRing(HubCpuArc, s.Cpu, ref _hubCpuRing);
            SetRing(HubGpuArc, s.Gpu, ref _hubGpuRing);
        }
        else if (_currentLayer == MonitorLayer)
        {
            MonCpuText.Text = MonitorView.Percent(s.Cpu);
            MonCpuSub.Text = $"потоков {s.Threads} · работает {MonitorView.Uptime(s.Uptime)}";
            var pts = new PointCollection();
            foreach (var (x, y) in MonitorView.Spark(s.CpuHistory)) pts.Add(new Point(x, y));
            pts.Freeze();
            MonCpuLine.Points = pts;
            MonRamText.Text = $"{MonitorView.Percent(s.RamPercent)} · {MonitorView.Bytes(s.RamUsedBytes)} из {MonitorView.Bytes(s.RamTotalBytes)}";
            MonGpuText.Text = "Видеокарта " + MonitorView.Percent(s.Gpu);
            MonNetDown.Text = "↓ " + MonitorView.Rate(s.NetDownBytesPerSec);
            MonNetUp.Text = "↑ " + MonitorView.Rate(s.NetUpBytesPerSec);
            MonDisks.Children.Clear();
            foreach (var d in s.Disks)
            {
                if (MonDisks.Children.Count == 3) break;
                MonDisks.Children.Add(new TextBlock { Text = MonitorView.Disk(d.Name, d.FreeBytes, d.TotalBytes), FontSize = 11, Opacity = 0.85, TextTrimming = TextTrimming.CharacterEllipsis });
            }
            RenderTop(s);
        }
    }

    private void RenderTop(SystemSnapshot s)
    {
        MonTopCpuButton.Opacity = _monTopMem ? 0.5 : 1;
        MonTopMemButton.Opacity = _monTopMem ? 1 : 0.5;
        MonTopPanel.Children.Clear();
        foreach (var a in _monTopMem ? s.TopMem : s.TopCpu)
        {
            var row = new Grid { Height = 22 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = a.Processes > 1 ? $"{a.Name} ×{a.Processes}" : a.Name;
            row.Children.Add(new TextBlock { Text = name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var val = new TextBlock
            {
                Text = _monTopMem ? MonitorView.Bytes(a.MemBytes) : MonitorView.Percent(a.CpuPercent),
                FontSize = 12, Opacity = 0.75, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(val, 1);
            row.Children.Add(val);
            MonTopPanel.Children.Add(row);
        }
    }

    private void MonTop_Click(object sender, RoutedEventArgs e)
    {
        _monTopMem = sender is Button { Tag: "mem" };
        if (_lastSnap != null) RenderTop(_lastSnap);
    }

    private (long Used, long Total) _hubRam;
    private bool _hubLoadWide = true;

    private void ApplyHubRamText() => HubRamText.Text = _hubLoadWide
        ? MonitorView.HubRam(_hubRam.Used, _hubRam.Total) : MonitorView.HubRamShort(_hubRam.Used, _hubRam.Total);

    private void HubLoadTile_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var (wide, w) = MonitorView.LoadTileLayout(e.NewSize.Width);
        HubRingsBox.Width = w;
        _hubLoadWide = wide;
        if (_hubRam.Total > 0) ApplyHubRamText();
        if (wide)
        {
            Grid.SetRow(HubRingsBox, 0); Grid.SetRowSpan(HubRingsBox, 2); Grid.SetColumn(HubRingsBox, 1); Grid.SetColumnSpan(HubRingsBox, 1);
            Grid.SetRow(HubLoadTexts, 0); Grid.SetRowSpan(HubLoadTexts, 2); Grid.SetColumnSpan(HubLoadTexts, 1);
            HubRingsBox.Margin = new Thickness(8, 0, 0, 0);
            HubLoadTexts.Margin = new Thickness(0);
            HubLoadTexts.HorizontalAlignment = HorizontalAlignment.Left;
            HubRamText.FontSize = 12; HubCpuSub.FontSize = 11;
            HubRamText.TextWrapping = TextWrapping.NoWrap; HubRamText.MaxHeight = double.PositiveInfinity;
            HubRamText.TextAlignment = HubCpuSub.TextAlignment = TextAlignment.Left;
        }
        else
        {
            Grid.SetRow(HubRingsBox, 0); Grid.SetRowSpan(HubRingsBox, 1); Grid.SetColumn(HubRingsBox, 0); Grid.SetColumnSpan(HubRingsBox, 2);
            Grid.SetRow(HubLoadTexts, 1); Grid.SetRowSpan(HubLoadTexts, 1); Grid.SetColumnSpan(HubLoadTexts, 2);
            HubRingsBox.Margin = new Thickness(0);
            HubLoadTexts.Margin = new Thickness(0, 2, 0, 0);
            HubLoadTexts.HorizontalAlignment = HorizontalAlignment.Center;
            HubRamText.FontSize = 9.5; HubCpuSub.FontSize = 9.5;
            HubRamText.TextWrapping = TextWrapping.Wrap; HubRamText.MaxHeight = 26; // короткая форма «ОЗУ 13,7/15,8 ГБ»; на крайний случай 2 строки
            HubRamText.TextAlignment = HubCpuSub.TextAlignment = TextAlignment.Center;
        }
    }

    private void HubLoad_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        try
        {
            _screens.Open(IslandScreen.Monitor);
            GoHover();
        }
        catch (Exception ex) { Log.Write($"monitor open failed: {ex.Message}"); }
    }
}
