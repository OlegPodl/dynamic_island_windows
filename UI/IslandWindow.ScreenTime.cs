using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// Экранное время (TV-139ui): плитка в хабе и экран «итог + приложения + игры». Данные читаем при показе хаба/экрана и при смене периода —
// без таймеров и потоков. Имена приложений — только Text (без разметки), с обрезкой и подсказкой.
public partial class IslandWindow
{
    private const double ScreenTimeRowHeight = 26, ScreenTimeSectionHeight = 24, ScreenTimeTotalHeight = 74;
    private ScreenTimeService? _screenTime;
    private int _screenTimeDays = 1;
    private double _screenTimeHeight = 16 + ListHeaderHeight + 8 + ScreenTimeTotalHeight + 40;

    internal void AttachScreenTime(ScreenTimeService service) => _screenTime = service;

    /// <summary>Текст плитки хаба: итог за сегодня (при показе хаба).</summary>
    private void UpdateScreenTile()
    {
        try
        {
            bool on = _screenTime?.Enabled == true;
            var text = ScreenTimeView.TileText(on, on ? _screenTime!.Total(1) : 0);
            if (HubScreenText.Text != text) HubScreenText.Text = text;
        }
        catch (Exception ex) { Log.Write($"screen tile failed: {ex.GetType().Name}"); }
    }

    private void HubScreen_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_hubEdit) return;
        try
        {
            _screens.Open(IslandScreen.ScreenTime);
            RefreshScreenTime();
        }
        catch (Exception ex) { Log.Write($"screen time open failed: {ex.GetType().Name}"); }
    }

    private void ScreenTimeDay_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out var d)) _screenTimeDays = d >= 7 ? 7 : 1;
        RefreshScreenTime();
    }

    private void RefreshScreenTime()
    {
        try { BuildScreenTime(); }
        catch (Exception ex) { Log.Write($"screen time failed: {ex.GetType().Name}"); }
        if (_screens.Current == IslandScreen.ScreenTime) GoHover();
    }

    private void BuildScreenTime()
    {
        ScreenTimePanel.Children.Clear();
        ScreenTimeTodayButton.Opacity = _screenTimeDays == 1 ? 1 : 0.55;
        ScreenTimeWeekButton.Opacity = _screenTimeDays == 7 ? 1 : 0.55;
        ScreenTimeTodayButton.FontWeight = _screenTimeDays == 1 ? FontWeights.SemiBold : FontWeights.Normal;
        ScreenTimeWeekButton.FontWeight = _screenTimeDays == 7 ? FontWeights.SemiBold : FontWeights.Normal;
        double h = 16 + ListHeaderHeight + 8;

        if (_screenTime?.Enabled != true)
        {
            ScreenTimePanel.Children.Add(Text("Учёт выключен", 17, FontWeights.SemiBold, 1, new Thickness(0, 8, 0, 2)));
            ScreenTimePanel.Children.Add(Text("Включите его в настройках, чтобы видеть статистику", 12, FontWeights.Normal, 0.6, new Thickness(0, 0, 0, 8)));
            _screenTimeHeight = h + 80;
            return;
        }

        long total = _screenTime.Total(_screenTimeDays);
        var apps = _screenTime.Top(_screenTimeDays, false, ScreenTimeView.TopApps);
        var games = _screenTime.Top(_screenTimeDays, true, ScreenTimeView.TopGames);
        long gameSec = 0;
        foreach (var g in _screenTime.Top(_screenTimeDays, true, int.MaxValue)) gameSec += g.Seconds;

        ScreenTimePanel.Children.Add(Text(ScreenTimeView.Duration(total), 28, FontWeights.SemiBold, 1, new Thickness(0, 2, 0, 0)));
        ScreenTimePanel.Children.Add(Text(ScreenTimeView.Subtitle(_screenTimeDays, gameSec), 12, FontWeights.Normal, 0.6, new Thickness(0, 0, 0, 8)));
        h += ScreenTimeTotalHeight;

        if (apps.Count == 0 && games.Count == 0)
        {
            ScreenTimePanel.Children.Add(Text("Пока нет данных", 13, FontWeights.Normal, 0.6, new Thickness(0, 6, 0, 8)));
            _screenTimeHeight = h + 40;
            return;
        }
        h += AddScreenTimeSection("Приложения", apps, null);
        if (games.Count > 0) h += AddScreenTimeSection("Игры", games, new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)));
        _screenTimeHeight = h + 8;
    }

    private double AddScreenTimeSection(string title, IReadOnlyList<ScreenTimeRow> rows, Brush? bar)
    {
        ScreenTimePanel.Children.Add(Text(title, 12, FontWeights.SemiBold, 0.8, new Thickness(0, 6, 0, 4)));
        foreach (var line in ScreenTimeView.Lines(rows)) ScreenTimePanel.Children.Add(BuildScreenTimeRow(line, bar));
        return ScreenTimeSectionHeight + rows.Count * ScreenTimeRowHeight;
    }

    private UIElement BuildScreenTimeRow(ScreenTimeLine line, Brush? barBrush)
    {
        var row = new Grid { Height = ScreenTimeRowHeight };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        var name = new TextBlock
        {
            Text = line.Name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = line.Name,
        };
        var track = new Border { Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)) };
        var bar = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, line.Fraction), GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, 1 - line.Fraction), GridUnitType.Star) });
        bar.Children.Add(track);
        Grid.SetColumnSpan(track, 2);
        var fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = barBrush ?? (Resources["IslandText"] as Brush ?? Brushes.White) };
        bar.Children.Add(fill);
        var time = new TextBlock { Text = line.Time, FontSize = 12, Opacity = 0.8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(bar, 1);
        Grid.SetColumn(time, 2);
        row.Children.Add(name);
        row.Children.Add(bar);
        row.Children.Add(time);
        System.Windows.Automation.AutomationProperties.SetName(row, line.Name + ", " + line.Time);
        return row;
    }

    private static TextBlock Text(string text, double size, FontWeight weight, double opacity, Thickness margin) =>
        new() { Text = text, FontSize = size, FontWeight = weight, Opacity = opacity, Margin = margin, TextTrimming = TextTrimming.CharacterEllipsis };
}
