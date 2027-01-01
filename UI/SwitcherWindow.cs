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
/// Переключатель окон (TV-131): лента-карусель (TV-143) — выбранное окно крупно по центру, соседи меньше; по своему сочетанию (системные клавиши не перехватываем).
/// Tab/→/↓ — следующее, Shift+Tab/←/↑ — предыдущее, Enter или клик — перейти, Delete — закрыть окно, Esc или потеря фокуса — выйти.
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
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _name = new();
    private readonly TextBlock _meta = new();
    private readonly Brush _text, _accent;
    private readonly int _radius;
    private readonly List<PipThumbnail?> _thumbs = new();
    private readonly List<ImageSource?> _icons = new(); // значки программ: копии картинок, живут только пока открыто окно
    private readonly List<(int Index, Border Slot, double W, double H)> _slots = new();
    private IntPtr _hwnd;
    private App? _app;
    private bool _syncQueued;
    private int _selected;
    private bool _closing;

    /// <param name="byHook">Открыто по Alt+Tab через перехватчик (TV-144): окно НЕ активируем — клавиши и отпускание Alt приходят хуком, а смена переднего окна при зажатом Alt сбрасывает его автомат (лента оставалась открытой).</param>
    public static void Toggle(SwitcherService service, double topOffset, Brush text, Brush background, Brush accent, bool byHook = false)
    {
        if (_current != null) { _current.Step(false); return; }
        var rows = SwitcherList.Rows(service.Snapshot()).ToList();
        if (rows.Count == 0) return;
        _current = new SwitcherWindow(service, rows, topOffset, text, background, accent, byHook);
        var w = _current;
        w.Show();
        if (w._closing || !w.IsVisible) return; // потеряли фокус прямо при показе и закрылись — Activate на закрытом окне бросает
        if (byHook) return; // фокус не берём: передний план остаётся у окна пользователя
        w.Activate();
        w.Focus();
    }

    private SwitcherWindow(SwitcherService service, List<SwitcherRow> rows, double topOffset, Brush text, Brush background, Brush accent, bool byHook)
    {
        ShowActivated = !byHook;
        _service = service;
        _rows = rows;
        _text = text;
        _accent = accent;
        var area = SystemParameters.WorkArea;
        _radius = SwitcherStrip.Radius(area.Width);
        _selected = WindowSwitch.InitialIndex(rows.Count);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = false; // слой WPF-прозрачности гасит DWM-миниатюры
        Background = background; // фон под тему пилюли, но без прозрачности: иначе DWM не рисует миниатюры
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = Math.Min(SwitcherStrip.WindowWidth(_radius), area.Width - 24);
        Title = "Переключатель окон";
        System.Windows.Automation.AutomationProperties.SetName(this, "Переключатель окон");
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + Math.Max(topOffset, 8) + 52;

        _name.FontSize = 16; _name.FontWeight = FontWeights.SemiBold; _name.Foreground = text; _name.TextAlignment = TextAlignment.Center; _name.TextTrimming = TextTrimming.CharacterEllipsis;
        _name.Margin = new Thickness(SwitcherStrip.Pad, 14, SwitcherStrip.Pad, 0);
        _meta.FontSize = 12; _meta.Foreground = text; _meta.Opacity = 0.6; _meta.TextAlignment = TextAlignment.Center; _meta.TextTrimming = TextTrimming.CharacterEllipsis;
        _meta.Margin = new Thickness(SwitcherStrip.Pad, 2, SwitcherStrip.Pad, 0);
        var hint = new TextBlock
        {
            Text = "Tab, ← → — выбрать · Enter — перейти · Del — закрыть окно · Esc — выход", FontSize = 11, Foreground = text, Opacity = 0.45,
            TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(SwitcherStrip.Pad, 12, SwitcherStrip.Pad, 14),
        };
        _strip.Margin = new Thickness(0, 20, 0, 0);
        var body = new StackPanel();
        body.Children.Add(_strip);
        body.Children.Add(_name);
        body.Children.Add(_meta);
        body.Children.Add(hint);
        Content = new Border
        {
            Background = background,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = body,
        };
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        PipThumbnail.RoundCorners(_hwnd); // Win11: скруглённые углы окна; на Win10 останутся прямыми
        foreach (var r in _rows) _thumbs.Add(Register(r.Window));
        foreach (var r in _rows) _icons.Add(SwitcherThumbs.WantsIcon(r.Window.Elevated) ? WindowIcon.Get((IntPtr)r.Window.Handle, r.Window.ExePath) : null);
        Paint();

        PreviewKeyDown += OnKey;
        // Открыто по Alt+Tab (TV-144): клавиши и отпускание Alt приходят от перехватчика, а не окну — Tab съеден, Alt отпущен вне окна
        _app = Application.Current as App;
        if (_app != null) _app.SwitcherKey += OnInterceptKey;
        Deactivated += (_, _) => CloseNow();
        Closed += (_, _) =>
        {
            ReleaseThumbs();
            _icons.Clear();
            if (_app != null) _app.SwitcherKey -= OnInterceptKey;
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
            if (t.Register(_hwnd, (IntPtr)w.Handle) && t.TryGetSourceSize(out var sw, out var sh) && SwitcherThumbs.Fit(sw, sh, SwitcherStrip.Box(0).W, SwitcherStrip.Box(0).H) != null) return t;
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

    /// <summary>Ставит миниатюры на места рамок; единожды на открытие/шаг, без таймера. Окна вне видимой ленты скрыты.</summary>
    private void SyncThumbs()
    {
        if (_closing || _hwnd == IntPtr.Zero) return;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        try
        {
            for (int i = 0; i < _thumbs.Count; i++)
            {
                var t = _thumbs[i];
                if (t == null) continue;
                var slot = _slots.FindIndex(x => x.Index == i);
                if (slot < 0) { t.Update(0, 0, 1, 1, false, false); continue; }
                var (_, border, bw, bh) = _slots[slot];
                var box = border.TransformToAncestor(this).TransformBounds(new Rect(0, 0, bw, bh));
                t.TryGetSourceSize(out var sw, out var sh);
                var f = SwitcherThumbs.Fit(sw, sh, bw, bh);
                if (f == null) { t.Update(0, 0, 1, 1, false, false); continue; }
                var (fx, fy, fw, fh) = f.Value;
                t.Update((int)Math.Round((box.Left + fx) * dpi), (int)Math.Round((box.Top + fy) * dpi),
                         (int)Math.Round(fw * dpi), (int)Math.Round(fh * dpi), true, false);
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
        _strip.Children.Clear();
        _slots.Clear();
        var (first, last) = SwitcherStrip.Visible(_selected, _rows.Count, _radius);
        for (int index = first; index <= last; index++)
        {
            int i = index;
            var r = _rows[i];
            var (bw, bh) = SwitcherStrip.Box(i - _selected);
            bool selected = i == _selected;
            bool hasThumb = i < _thumbs.Count && _thumbs[i] != null;
            var icon = new TextBlock
            {
                Text = "\uE737", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = selected ? 40 : 24,
                Foreground = _text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Opacity = r.Window.Minimized ? 0.5 : 1, Visibility = hasThumb ? Visibility.Collapsed : Visibility.Visible,
            };
            // Рамка под миниатюру: DWM рисует поверх неё; без миниатюры в рамке иконка. Выбранная — в рамке цвета акцента темы
            // Свёрнутое окно: снимок, сделанный при сворачивании (TV-176); нет снимка — иконка
            var snap = !hasThumb && r.Window.Minimized ? MinimizeSnapshots.Get(r.Window.Handle) : null;
            if (snap != null) icon.Visibility = Visibility.Collapsed;
            var slot = new Border
            {
                Width = bw, Height = bh, CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(0x14, 255, 255, 255)),
                Child = snap != null ? new Image { Source = snap, Stretch = Stretch.Uniform, Opacity = 0.7 } : icon,
            };
            _slots.Add((i, slot, bw, bh));
            // Значок программы — в полосе под рамкой справа: DWM рисует миниатюру поверх всего, что внутри рамки
            double iconSize = selected ? 24 : 16;
            var panel = new StackPanel();
            panel.Children.Add(slot);
            if (i < _icons.Count && _icons[i] != null)
                panel.Children.Add(new Image { Source = _icons[i], Width = iconSize, Height = iconSize, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 4, 0) });
            var cell = new Border
            {
                Child = panel, Padding = new Thickness(4), CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand,
                Margin = new Thickness(i == first ? 0 : SwitcherStrip.Gap, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom,
                BorderThickness = new Thickness(2), BorderBrush = selected ? _accent : Brushes.Transparent,
                Opacity = selected ? 1 : 0.7,
            };
            System.Windows.Automation.AutomationProperties.SetName(cell, r.Title);
            cell.MouseLeftButtonUp += (_, ev) => { _selected = i; ev.Handled = true; Go(); };
            _strip.Children.Add(cell);
        }
        if (_selected >= 0 && _selected < _rows.Count)
        {
            var cur = _rows[_selected];
            _name.Text = cur.Title;
            _meta.Text = cur.Sub.Length > 0 ? cur.Sub + " · " + SwitcherStrip.Counter(_selected, _rows.Count) : SwitcherStrip.Counter(_selected, _rows.Count);
        }
        QueueSync();
    }

    /// <summary>Alt+Tab через перехватчик: Next/Prev двигают выбор, Commit (Alt отпущен) активирует выбранное, Cancel (Esc) закрывает. Окно при этом не теряет смысла от потери Alt.</summary>
    private void OnInterceptKey(InterceptAction a)
    {
        if (_closing) return;
        switch (a)
        {
            case InterceptAction.SwitcherNext: Step(false); break;
            case InterceptAction.SwitcherPrev: Step(true); break;
            case InterceptAction.SwitcherCommit: Go(); break;
            case InterceptAction.SwitcherCancel: CloseNow(); break;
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
        if (removed < _thumbs.Count) { _thumbs[removed]?.Dispose(); _thumbs.RemoveAt(removed); }
        if (removed < _icons.Count) _icons.RemoveAt(removed);
        _selected = SwitcherList.SelectionAfterRemove(removed, _rows.Count);
        if (_selected < 0) { CloseNow(); return; }
        Paint();
    }
}
