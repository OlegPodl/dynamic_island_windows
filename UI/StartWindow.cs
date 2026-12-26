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
    private static StartWindow? _current;

    private readonly StartService _service;
    private readonly TextBox _box = new();
    private readonly StackPanel _list = new();
    private readonly List<Cell> _cells = new();
    private const double RowHeight = 48;
    private int _first;
    private StartService.Result? _last;     // последний ответ службы: откуда догружать
    private string _query = "";
    private bool _loading;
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
        // окно не растёт: ячеек не больше VisibleRows, содержимое подменяется при прокрутке (виртуализация, без полосы)
        body.Children.Add(_list);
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
        PreviewMouseWheel += (_, e) => { if (_items.Count == 0) return; e.Handled = true; Scroll(e.Delta > 0 ? -3 : 3); };
        Deactivated += (_, _) => CloseNow();
        Closed += (_, _) => { _cts?.Cancel(); _cts?.Dispose(); if (_current == this) _current = null; };
    }

    private void CloseNow()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }

    private sealed class Cell
    {
        public Border Border = null!;
        public TextBlock Icon = null!, Title = null!, Sub = null!;
    }

    private async System.Threading.Tasks.Task SearchAsync(string text)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        var cts = _cts = new CancellationTokenSource();
        _loading = false;
        _last = null;
        var q = _query = (text ?? "").Trim();
        if (q.Length == 0) { Render(Array.Empty<StartEntry>()); return; }
        try
        {
            await System.Threading.Tasks.Task.Delay(StartList.DebounceMs, cts.Token); // следующая буква отменит до запроса к индексу
            var r = await _service.SearchAsync(q, StartList.MaxApps, StartList.PageFiles, cts.Token);
            if (cts.IsCancellationRequested || _closing) return;
            _last = r;
            Render(StartList.Build(r.Apps, r.Files), q);
            TryLoadMore();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Write($"start search failed: {ex.GetType().Name}"); }
    }

    /// <summary>Подгрузка следующей порции файлов того же запроса; новый ввод отменяет её (тот же токен) и сбрасывает состояние.</summary>
    private async void TryLoadMore()
    {
        var last = _last;
        var cts = _cts;
        if (last == null || cts == null || !StartList.NeedMore(_selected, _items.Count, last.Exhausted, _loading)) return;
        _loading = true;
        try
        {
            var r = await _service.MoreFilesAsync(last, StartList.PageFiles, cts.Token);
            if (cts.IsCancellationRequested || _closing || !ReferenceEquals(_cts, cts)) return;
            _last = r;
            foreach (var f in r.Files) _items.Add(new StartEntry(f.Name, f.IsFolder ? "Папка · " + f.Path : f.Path, false, f.IsFolder, null, f));
            Paint();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Write($"start more failed: {ex.GetType().Name}"); if (_last != null) _last = _last with { Exhausted = true }; }
        finally { if (ReferenceEquals(_cts, cts)) _loading = false; }
        if (!cts.IsCancellationRequested && !_closing) TryLoadMore(); // список ещё короткий — просим следующую порцию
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

    /// <summary>Ячеек ровно столько, сколько строк видно (не больше VisibleRows); содержимое берётся из _items[_first + i].</summary>
    private void Paint()
    {
        int need = Math.Min(StartList.VisibleRows, _items.Count);
        while (_cells.Count > need) { _list.Children.RemoveAt(_cells.Count - 1); _cells.RemoveAt(_cells.Count - 1); }
        while (_cells.Count < need) { var c = MakeCell(_cells.Count); _cells.Add(c); _list.Children.Add(c.Border); }
        Highlight();
    }

    private Cell MakeCell(int slot)
    {
        var c = new Cell
        {
            Icon = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 17, Foreground = _text, Width = 28, VerticalAlignment = VerticalAlignment.Center },
            Title = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = _text, TextTrimming = TextTrimming.CharacterEllipsis },
            Sub = new TextBlock { FontSize = 11, Foreground = _text, Opacity = 0.55, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(c.Title);
        texts.Children.Add(c.Sub);
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(c.Icon);
        Grid.SetColumn(texts, 1);
        row.Children.Add(texts);
        c.Border = new Border { Child = row, Height = RowHeight, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand };
        c.Border.MouseLeftButtonUp += (_, ev) => { int i = _first + slot; if (i < _items.Count) { _selected = i; ev.Handled = true; Open(); } };
        return c;
    }

    private static readonly Brush SelectedBrush = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255));

    /// <summary>Окно прокрутки так, чтобы выделенная была видна; ячейки получают свои строки, подсвечивается выделенная.</summary>
    private void Highlight()
    {
        _first = StartList.FirstVisible(_selected, _first, _items.Count);
        for (int i = 0; i < _cells.Count; i++)
        {
            int idx = _first + i;
            if (idx >= _items.Count) break;
            var e = _items[idx];
            var c = _cells[i];
            c.Icon.Text = e.IsApp ? "\uE71D" : e.IsFolder ? "\uE8B7" : "\uE8A5";
            c.Title.Text = e.Title;
            c.Sub.Text = e.Sub;
            c.Border.Background = idx == _selected ? SelectedBrush : Brushes.Transparent;
            System.Windows.Automation.AutomationProperties.SetName(c.Border, e.Title);
        }
        TryLoadMore();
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
        // пока не всё подгружено, с последней строки на первую не прыгаем: ждём следующую порцию
        _selected = StartList.Step(_selected, _items.Count, delta, _last?.Exhausted ?? true);
        Highlight();
    }

    /// <summary>Страница вверх/вниз без круга: упираемся в края.</summary>
    private void Jump(int delta)
    {
        if (_items.Count == 0) return;
        _selected = Math.Clamp(_selected + delta, 0, _items.Count - 1);
        Highlight();
    }

    /// <summary>Колесо: окно двигается, выделение остаётся в нём.</summary>
    private void Scroll(int rows)
    {
        if (_items.Count == 0) return;
        _first = Math.Clamp(_first + rows, 0, Math.Max(0, _items.Count - StartList.VisibleRows));
        _selected = Math.Clamp(_selected, _first, Math.Min(_items.Count - 1, _first + StartList.VisibleRows - 1));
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
