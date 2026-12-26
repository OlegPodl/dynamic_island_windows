using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

/// <summary>
/// Окно «Пуск»-поиска (TV-130): строка ввода и до 50 результатов (видно 12, остальные листаются стрелками) — приложения, затем файлы. Живёт, только пока открыто:
/// постоянных потоков и таймеров нет, поиск запускается на каждый ввод и отменяет предыдущий. Enter — открыть выбранное,
/// стрелки — выбор, Esc или потеря фокуса — закрыть. Само окно ничего не запускает: только вызывает StartService.Launch/OpenFile,
/// а те проверяют id и путь по последнему результату.
/// </summary>
internal sealed class StartWindow : Window
{
    private const int Rows = StartList.MaxRows;
    private static StartWindow? _current;

    private readonly StartService _service;
    private readonly TextBox _box = new();
    private readonly StackPanel _list = new();
    private readonly System.Windows.Controls.ScrollViewer _scroll = new();
    private readonly List<Border> _cells = new();
    private const double RowHeight = 48;
    private int _first;
    private readonly TextBlock _empty = new();
    private readonly List<StartEntry> _items = new();
    private CancellationTokenSource? _cts;
    private int _selected;
    private bool _closing;
    private readonly Brush _text;

    /// <summary>Открыть поиск; повторный вызов (то же сочетание) закрывает уже открытое окно.</summary>
    public static void Toggle(StartService service, double topOffset, Brush text)
    {
        if (_current != null) { _current.CloseNow(); return; }
        _current = new StartWindow(service, topOffset, text);
        _current.Show();
        _current.Activate();
        _current._box.Focus();
    }

    private StartWindow(StartService service, double topOffset, Brush text)
    {
        _service = service;
        _text = text;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 540;
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + Math.Max(topOffset, 8) + 52;
        Title = "Поиск";
        System.Windows.Automation.AutomationProperties.SetName(this, "Поиск приложений и файлов");

        _box.FontSize = 17;
        _box.Foreground = text;
        _box.CaretBrush = text;
        _box.Background = Brushes.Transparent;
        _box.BorderThickness = new Thickness(0);
        _box.VerticalContentAlignment = VerticalAlignment.Center;
        _box.MaxLength = StartSearch.MaxQuery;
        System.Windows.Automation.AutomationProperties.SetAutomationId(_box, "StartSearchBox");
        System.Windows.Automation.AutomationProperties.SetName(_box, "Запрос");
        _box.TextChanged += (_, _) => _ = SearchAsync(_box.Text);

        var glyph = new TextBlock
        {
            Text = "\uE721", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16,
            Foreground = text, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        };
        var head = new Grid { Margin = new Thickness(18, 14, 18, 10) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(glyph);
        Grid.SetColumn(_box, 1);
        head.Children.Add(_box);

        _empty.Text = "Начните вводить название приложения или файла";
        _empty.Foreground = text; _empty.Opacity = 0.5; _empty.FontSize = 12;
        _empty.Margin = new Thickness(20, 2, 20, 14);

        var body = new StackPanel();
        body.Children.Add(head);
        body.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)) });
        _list.Margin = new Thickness(8, 6, 8, 8);
        // окно не растёт: видно VisibleRows строк, остальные листаются стрелками (полосы нет)
        _scroll.VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Hidden;
        _scroll.HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled;
        _scroll.MaxHeight = StartList.VisibleRows * RowHeight + 14;
        _scroll.Content = _list;
        body.Children.Add(_scroll);
        body.Children.Add(_empty);

        Content = new Border
        {
            CornerRadius = new CornerRadius(22),
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x10, 0x10, 0x10)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = body,
        };

        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => CloseNow();
        Closed += (_, _) => { _cts?.Cancel(); _cts?.Dispose(); if (_current == this) _current = null; };
    }

    private void CloseNow()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }

    private async System.Threading.Tasks.Task SearchAsync(string text)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        var cts = _cts = new CancellationTokenSource();
        var q = (text ?? "").Trim();
        if (q.Length == 0) { Render(Array.Empty<StartEntry>()); return; }
        try
        {
            var r = await _service.SearchAsync(q, StartList.MaxApps, StartList.MaxFiles, cts.Token);
            if (cts.IsCancellationRequested || _closing) return;
            var items = StartList.Build(r.Apps, r.Files, Rows);
            Render(items, q);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Write($"start search failed: {ex.GetType().Name}"); }
    }

    private void Render(IReadOnlyList<StartEntry> items, string? query = null)
    {
        _items.Clear();
        _items.AddRange(items);
        _selected = 0;
        _first = 0;
        _empty.Text = query == null ? "Начните вводить название приложения или файла" : "Ничего не найдено";
        _empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Paint();
    }

    /// <summary>Строки строятся один раз на результат; стрелки только перекрашивают выделение и двигают окно прокрутки.</summary>
    private void Paint()
    {
        _list.Children.Clear();
        _cells.Clear();
        for (int i = 0; i < _items.Count; i++)
        {
            int index = i;
            var e = _items[i];
            var icon = new TextBlock
            {
                Text = e.IsApp ? "\uE71D" : e.IsFolder ? "\uE8B7" : "\uE8A5", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 17,
                Foreground = _text, Width = 28, VerticalAlignment = VerticalAlignment.Center,
            };
            var title = new TextBlock { Text = e.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = _text, TextTrimming = TextTrimming.CharacterEllipsis };
            var sub = new TextBlock { Text = e.Sub, FontSize = 11, Foreground = _text, Opacity = 0.55, TextTrimming = TextTrimming.CharacterEllipsis };
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(title);
            texts.Children.Add(sub);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(icon);
            Grid.SetColumn(texts, 1);
            row.Children.Add(texts);
            var cell = new Border
            {
                Child = row, Height = RowHeight, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand,
                Background = index == _selected ? new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)) : Brushes.Transparent,
            };
            System.Windows.Automation.AutomationProperties.SetName(cell, e.Title);
            cell.MouseLeftButtonUp += (_, ev) => { _selected = index; ev.Handled = true; Open(); };
            _list.Children.Add(cell);
            _cells.Add(cell);
        }
        Highlight();
    }

    private static readonly Brush SelectedBrush = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255));

    private void Highlight()
    {
        for (int i = 0; i < _cells.Count; i++) _cells[i].Background = i == _selected ? SelectedBrush : Brushes.Transparent;
        _first = StartList.FirstVisible(_selected, _first, _items.Count);
        _scroll.ScrollToVerticalOffset(_first * RowHeight);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: e.Handled = true; CloseNow(); break;
            case Key.Down: e.Handled = true; Move(+1); break;
            case Key.Up: e.Handled = true; Move(-1); break;
            case Key.PageDown: e.Handled = true; Jump(+StartList.VisibleRows); break;
            case Key.PageUp: e.Handled = true; Jump(-StartList.VisibleRows); break;
            case Key.Enter: e.Handled = true; Open(); break;
        }
    }

    private void Move(int delta)
    {
        if (_items.Count == 0) return;
        _selected = StartList.Step(_selected, _items.Count, delta);
        Highlight();
    }

    /// <summary>Страница вверх/вниз без круга: упираемся в края.</summary>
    private void Jump(int delta)
    {
        if (_items.Count == 0) return;
        _selected = Math.Clamp(_selected + delta, 0, _items.Count - 1);
        Highlight();
    }

    private void Open()
    {
        if (_selected < 0 || _selected >= _items.Count) return;
        var e = _items[_selected];
        bool ok = false;
        try
        {
            if (e.App != null) ok = _service.Launch(e.App);
            else if (e.File != null) ok = _service.OpenFile(e.File);
        }
        catch (Exception ex) { Log.Write($"start open failed: {ex.GetType().Name}"); }
        if (ok) CloseNow();
    }
}
