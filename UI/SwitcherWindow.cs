using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

/// <summary>
/// Переключатель окон (TV-131): список окон как у Alt+Tab, по своему сочетанию (системные клавиши не перехватываем).
/// Tab/↓/→ — следующее, Shift+Tab/↑/← — предыдущее, Enter или клик — перейти, Delete — закрыть окно, Esc или потеря фокуса — выйти.
/// Повторное сочетание, пока окно открыто, листает дальше. Список строится при открытии (EnumWindows), потом ничего не работает:
/// таймеров, потоков и хуков нет, окно существует только пока открыто.
/// Миниатюры окон (TV-137) рисует DWM: регистрируются при открытии, снимаются при закрытии окна переключателя, по Delete и при смене списка;
/// свёрнутые окна и те, что не отдали миниатюру, остаются с иконкой. Окно без прозрачности WPF — иначе DWM не рисует миниатюру.
/// </summary>
internal sealed class SwitcherWindow : Window
{
    private static SwitcherWindow? _current;

    private readonly SwitcherService _service;
    private readonly List<SwitcherRow> _rows;
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _scroll = new();
    private readonly Brush _text;
    private readonly List<PipThumbnail?> _thumbs = new();
    private readonly List<Border> _slots = new();
    private const double ThumbW = 96, ThumbH = 54;
    private IntPtr _hwnd;
    private bool _syncQueued;
    private int _selected;
    private bool _closing;

    public static void Toggle(SwitcherService service, double topOffset, Brush text)
    {
        if (_current != null) { _current.Step(false); return; }
        var rows = SwitcherList.Rows(service.Snapshot()).ToList();
        if (rows.Count == 0) return;
        _current = new SwitcherWindow(service, rows, topOffset, text);
        var w = _current;
        w.Show();
        if (w._closing || !w.IsVisible) return; // потеряли фокус прямо при показе и закрылись — Activate на закрытом окне бросает
        w.Activate();
        w.Focus();
    }

    private SwitcherWindow(SwitcherService service, List<SwitcherRow> rows, double topOffset, Brush text)
    {
        _service = service;
        _rows = rows;
        _text = text;
        _selected = WindowSwitch.InitialIndex(rows.Count);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = false; // слой WPF-прозрачности гасит DWM-миниатюры
        Background = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10));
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
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = body,
        };
        _scroll.ScrollChanged += (_, _) => QueueSync();
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        PipThumbnail.RoundCorners(_hwnd); // Win11: скруглённые углы окна; на Win10 останутся прямыми
        foreach (var r in _rows) _thumbs.Add(Register(r.Window));
        Paint();

        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => CloseNow();
        Closed += (_, _) =>
        {
            ReleaseThumbs();
            if (_current == this) _current = null;
            // Окно и его дерево — мусор: один раз собираем сразу после закрытия, а не ждём сброс раз в 15 минут (без таймера: после очереди ввода)
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => GC.Collect(2, GCCollectionMode.Forced, true, true)));
        };
    }

    private PipThumbnail? Register(SwitchWindow w)
    {
        if (!SwitcherThumbs.WantsThumb(w.Minimized)) return null;
        var t = new PipThumbnail();
        try
        {
            if (t.Register(_hwnd, (IntPtr)w.Handle) && t.TryGetSourceSize(out var sw, out var sh) && SwitcherThumbs.Fit(sw, sh, ThumbW, ThumbH) != null) return t;
        }
        catch (Exception ex) { Log.Write($"switcher thumb failed: {ex.GetType().Name}"); }
        t.Dispose();
        return null;
    }

    private void ReleaseThumbs()
    {
        foreach (var t in _thumbs) t?.Dispose();
        _thumbs.Clear();
    }

    private void QueueSync()
    {
        if (_syncQueued) return;
        _syncQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { _syncQueued = false; SyncThumbs(); }));
    }

    /// <summary>Ставит миниатюры на места рамок; единожды на открытие/шаг/прокрутку, без таймера.</summary>
    private void SyncThumbs()
    {
        if (_closing || _hwnd == IntPtr.Zero) return;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        try
        {
            var view = _scroll.TransformToAncestor(this).TransformBounds(new Rect(0, 0, _scroll.ViewportWidth, _scroll.ViewportHeight));
            for (int i = 0; i < _thumbs.Count && i < _slots.Count; i++)
            {
                var t = _thumbs[i];
                if (t == null) continue;
                var box = _slots[i].TransformToAncestor(this).TransformBounds(new Rect(0, 0, ThumbW, ThumbH));
                bool vis = SwitcherThumbs.FullyVisible(box.Top, box.Bottom, view.Top, view.Bottom);
                t.TryGetSourceSize(out var sw, out var sh);
                var f = SwitcherThumbs.Fit(sw, sh, ThumbW, ThumbH);
                if (f == null) { t.Update(0, 0, 1, 1, false, false); continue; }
                var (fx, fy, fw, fh) = f.Value;
                t.Update((int)Math.Round((box.Left + fx) * dpi), (int)Math.Round((box.Top + fy) * dpi),
                         (int)Math.Round(fw * dpi), (int)Math.Round(fh * dpi), vis, false);
            }
        }
        catch (Exception ex) { Log.Write($"switcher thumb layout failed: {ex.GetType().Name}"); }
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
        _slots.Clear();
        for (int i = 0; i < _rows.Count; i++)
        {
            int index = i;
            var r = _rows[i];
            bool hasThumb = index < _thumbs.Count && _thumbs[index] != null;
            var icon = new TextBlock
            {
                Text = "\uE737", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = hasThumb ? 22 : 17,
                Foreground = _text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Opacity = r.Window.Minimized ? 0.5 : 1, Visibility = hasThumb ? Visibility.Collapsed : Visibility.Visible,
            };
            // Рамка под миниатюру: DWM рисует поверх неё; без миниатюры в рамке иконка
            var slot = new Border
            {
                Width = ThumbW, Height = ThumbH, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 12, 0),
                Background = new SolidColorBrush(Color.FromArgb(0x14, 255, 255, 255)), Child = icon,
            };
            _slots.Add(slot);
            var t = new TextBlock { Text = r.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = _text, TextTrimming = TextTrimming.CharacterEllipsis };
            var sub = new TextBlock { Text = r.Sub, FontSize = 11, Foreground = _text, Opacity = 0.55, TextTrimming = TextTrimming.CharacterEllipsis };
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(t);
            if (r.Sub.Length > 0) texts.Children.Add(sub);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(slot);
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
        QueueSync();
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
        if (removed < _thumbs.Count) { _thumbs[removed]?.Dispose(); _thumbs.RemoveAt(removed); }
        _selected = SwitcherList.SelectionAfterRemove(removed, _rows.Count);
        if (_selected < 0) { CloseNow(); return; }
        Paint();
    }
}
