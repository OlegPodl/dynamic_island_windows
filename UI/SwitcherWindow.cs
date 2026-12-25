using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

/// <summary>
/// Переключатель окон (TV-131): список окон как у Alt+Tab, по своему сочетанию (системные клавиши не перехватываем).
/// Tab/↓/→ — следующее, Shift+Tab/↑/← — предыдущее, Enter или клик — перейти, Delete — закрыть окно, Esc или потеря фокуса — выйти.
/// Повторное сочетание, пока окно открыто, листает дальше. Список строится при открытии (EnumWindows), потом ничего не работает:
/// таймеров, потоков и хуков нет, окно существует только пока открыто.
/// </summary>
internal sealed class SwitcherWindow : Window
{
    private static SwitcherWindow? _current;

    private readonly SwitcherService _service;
    private readonly List<SwitcherRow> _rows;
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _scroll = new();
    private readonly Brush _text;
    private int _selected;
    private bool _closing;

    public static void Toggle(SwitcherService service, double topOffset, Brush text)
    {
        if (_current != null) { _current.Step(false); return; }
        var rows = SwitcherList.Rows(service.Snapshot()).ToList();
        if (rows.Count == 0) return;
        _current = new SwitcherWindow(service, rows, topOffset, text);
        _current.Show();
        _current.Activate();
        _current.Focus();
    }

    private SwitcherWindow(SwitcherService service, List<SwitcherRow> rows, double topOffset, Brush text)
    {
        _service = service;
        _rows = rows;
        _text = text;
        _selected = WindowSwitch.InitialIndex(rows.Count);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 540;
        Title = "Переключатель окон";
        System.Windows.Automation.AutomationProperties.SetName(this, "Переключатель окон");
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + Math.Max(topOffset, 8) + 52;

        var title = new TextBlock { Text = "Окна", FontSize = 12, Foreground = text, Opacity = 0.55, Margin = new Thickness(20, 14, 20, 6) };
        _list.Margin = new Thickness(8, 0, 8, 8);
        _scroll.Content = _list;
        _scroll.MaxHeight = 440;
        _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        var body = new StackPanel();
        body.Children.Add(title);
        body.Children.Add(_scroll);
        Content = new Border
        {
            CornerRadius = new CornerRadius(22),
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x10, 0x10, 0x10)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = body,
        };
        Paint();

        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => CloseNow();
        Closed += (_, _) => { if (_current == this) _current = null; };
    }

    private void CloseNow()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }

    private void Step(bool backwards)
    {
        _selected = WindowSwitch.Move(_selected, _rows.Count, backwards);
        Paint();
    }

    private void Paint()
    {
        _list.Children.Clear();
        for (int i = 0; i < _rows.Count; i++)
        {
            int index = i;
            var r = _rows[i];
            var icon = new TextBlock
            {
                Text = "\uE737", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 17,
                Foreground = _text, Width = 28, VerticalAlignment = VerticalAlignment.Center, Opacity = r.Window.Minimized ? 0.5 : 1,
            };
            var t = new TextBlock { Text = r.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = _text, TextTrimming = TextTrimming.CharacterEllipsis };
            var sub = new TextBlock { Text = r.Sub, FontSize = 11, Foreground = _text, Opacity = 0.55, TextTrimming = TextTrimming.CharacterEllipsis };
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(t);
            if (r.Sub.Length > 0) texts.Children.Add(sub);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(icon);
            Grid.SetColumn(texts, 1);
            row.Children.Add(texts);
            var cell = new Border
            {
                Child = row, Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand,
                Background = index == _selected ? new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)) : Brushes.Transparent,
            };
            System.Windows.Automation.AutomationProperties.SetName(cell, r.Title);
            cell.MouseLeftButtonUp += (_, ev) => { _selected = index; ev.Handled = true; Go(); };
            _list.Children.Add(cell);
            if (index == _selected) cell.BringIntoView();
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (e.Key)
        {
            case Key.Escape: e.Handled = true; CloseNow(); break;
            case Key.Tab: e.Handled = true; Step(shift); break;
            case Key.Down: case Key.Right: e.Handled = true; Step(false); break;
            case Key.Up: case Key.Left: e.Handled = true; Step(true); break;
            case Key.Enter: e.Handled = true; Go(); break;
            case Key.Delete: e.Handled = true; CloseSelected(); break;
        }
    }

    /// <summary>Сначала закрываем своё окно (фокус свободен), потом выводим выбранное вперёд.</summary>
    private void Go()
    {
        if (_selected < 0 || _selected >= _rows.Count) return;
        var w = _rows[_selected].Window;
        CloseNow();
        try { _service.Activate(w); }
        catch (Exception ex) { Log.Write($"switcher activate failed: {ex.GetType().Name}"); }
    }

    private void CloseSelected()
    {
        if (_selected < 0 || _selected >= _rows.Count) return;
        var w = _rows[_selected].Window;
        bool ok = false;
        try { ok = _service.Close(w); }
        catch (Exception ex) { Log.Write($"switcher close failed: {ex.GetType().Name}"); }
        if (!ok) return; // администраторское окно или уже закрыто — строку не трогаем
        int removed = _selected;
        _rows.RemoveAt(removed);
        _selected = SwitcherList.SelectionAfterRemove(removed, _rows.Count);
        if (_selected < 0) { CloseNow(); return; }
        Paint();
    }
}
