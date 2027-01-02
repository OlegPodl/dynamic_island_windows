using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// расстановка плиток хаба: режим правки включается карандашом внизу, пока он открыт — тап по плитке и тап по другой меняют их местами.
// Вне режима правки здесь нет ни таймеров, ни анимаций, ни подписок на события; пунктир рисуется один раз на открытие/действие.
public partial class IslandWindow
{
    // Шапка и буфер — постоянные секции хаба, не плитки: не двигаются и не участвуют в правке. Плитки главной — нижний ряд.
    private static readonly (int Row, int Col)[] MainCells = { (4, 0), (4, 2), (4, 0), (4, 2) }; // на главной не больше двух плиток (шапка и буфер — секции), каждая в две колонки
    private static bool IsFixedSection(string id) => id is "clock" or "clip";

    private HubTileLayout _tileLayout = new();
    private bool _tilesApplied;
    private AppSettings? _settings;
    private bool _hubEdit;
    private bool _layoutDirty;
    private string? _heldTile;
    private Dictionary<string, FrameworkElement>? _tileById;

    private Dictionary<string, FrameworkElement> TileById => _tileById ??= new()
    {
        ["clock"] = HubClockTile, ["clip"] = HubClipTile, ["load"] = HubLoadTile, ["claude"] = HubClaudeTile,
        ["pomo"] = HubPomoTile, ["commands"] = HubCommandsTile, ["bell"] = HubBellTile, ["audio"] = HoverAudioButton,
        ["bt"] = HubBtTile, ["screenshot"] = HubScreenshotTile, ["shelf"] = HubShelfTile, ["picker"] = HubPickerTile,
        ["screentext"] = HubScreenTextTile, ["settings"] = HubSettingsTile,
        ["wifi"] = HubWifiTile, ["btradio"] = HubBtRadioTile, ["screen"] = HubScreenTile,
    };

    private void AttachHubEdit()
    {
        HubMainPage.PreviewMouseLeftButtonDown += HubEditPreviewDown;
        HubToolsPage.PreviewMouseLeftButtonDown += HubEditPreviewDown;
        HubMainPage.PreviewMouseLeftButtonUp += HubEditPreviewUp;
        HubToolsPage.PreviewMouseLeftButtonUp += HubEditPreviewUp;
    }

    /// <summary>Подхватить сохранённую расстановку: раскладываем плитки заново, только если она отличается от текущей.</summary>
    private void LoadTileLayout(AppSettings s)
    {
        _settings = s;
        _volRev++; // подменённые настройки — список для слежения передать заново
        EnsureVolumeRestorer(); // TV-181: слежение за новыми аудиосессиями — с запуска, не дожидаясь медиа
        var layout = s.HubTileCells != null ? HubTileLayout.FromCells(s.HubTileCells) : HubTileLayout.From(s.HubTileOrder);
        if (_tilesApplied && layout.Cells.SequenceEqual(_tileLayout.Cells)) return; // первый раз раскладываем всегда: в XAML плитки без строки/столбца
        _tilesApplied = true;
        _tileLayout = layout;
        ApplyTileLayout();
    }

    /// <summary>Разложить плитки по местам: главная — ячейки справа от плеера, инструменты — по порядку в сетке 5×2.</summary>
    private void ApplyTileLayout()
    {
        foreach (var kv in TileById)
            if (!IsFixedSection(kv.Key)) (VisualTreeHelper.GetParent(kv.Value) as Panel)?.Children.Remove(kv.Value);

        foreach (var id in _tileLayout.Page(0).Where(i => !IsFixedSection(i)))
            HubMainPage.Children.Add(TileById[id]);
        // страница инструментов — сетка 5×3: плитка в своей ячейке, пустые и скрытые (нет устройства) ячейки остаются на месте
        var tools = _tileLayout.ToolPage;
        for (int i = 0; i < tools.Count; i++)
        {
            var id = tools[i];
            if (id == null || IsFixedSection(id)) continue;
            var el = TileById[id];
            Grid.SetRow(el, i / HubTileLayout.ToolColumns);
            Grid.SetColumn(el, i % HubTileLayout.ToolColumns);
            Grid.SetColumnSpan(el, 1); // плитка с главной приходит с двумя колонками — на страницу инструментов только одна
            HubToolsPage.Children.Add(el);
        }
        ReflowMainTiles();
    }

    /// <summary>Расставить плитки главной по ячейкам: скрытые не занимают места, видимые смыкаются.</summary>
    private void ReflowMainTiles()
    {
        var els = _tileLayout.Page(0).Where(id => !IsFixedSection(id)).Select(id => TileById[id]).ToList();
        var cells = HubTileLayout.MainCellsFor(els.Select(el => el.Visibility == Visibility.Visible).ToList());
        for (int i = 0; i < els.Count; i++)
        {
            Grid.SetRow(els[i], MainCells[cells[i]].Row);
            Grid.SetColumn(els[i], MainCells[cells[i]].Col);
            Grid.SetColumnSpan(els[i], 2);
        }
        RefreshHubEdit();
    }

    private void HubEdit_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_hubEdit) ExitHubEdit(); else EnterHubEdit();
    }

    private void EnterHubEdit()
    {
        _hubEdit = true;
        _heldTile = null;
        HubEditButton.Content = "";
        HubEditButton.Opacity = 1;
        HubEditButton.ToolTip = "Готово";
        System.Windows.Automation.AutomationProperties.SetName(HubEditButton, "Готово");
        HubEditHint.Visibility = Visibility.Visible;
        HubEditOverlay.Visibility = Visibility.Visible;
        RefreshHubEdit();
    }

    /// <summary>Выйти из режима правки и, если расстановка менялась, сохранить её. Безопасно звать, когда режим выключен.</summary>
    private void ExitHubEdit()
    {
        if (!_hubEdit) return;
        _hubEdit = false;
        _heldTile = null;
        HubEditButton.Content = "";
        HubEditButton.Opacity = 0.6;
        HubEditButton.ToolTip = "Расставить плитки";
        System.Windows.Automation.AutomationProperties.SetName(HubEditButton, "Расставить плитки");
        HubEditHint.Visibility = Visibility.Collapsed;
        HubEditOverlay.Children.Clear();
        HubEditOverlay.Visibility = Visibility.Collapsed;
        if (_layoutDirty && _settings != null)
        {
            _settings.HubTileCells = _tileLayout.IsDefault ? null : _tileLayout.Cells.Select(c => c ?? "").ToArray();
            _settings.HubTileOrder = null; // старый формат заменён ячейками
            _settings.Save();
        }
        _layoutDirty = false;
    }

    private void HubEditPreviewDown(object sender, MouseButtonEventArgs e)
    {
        if (_hubEdit) e.Handled = true; // плитки в режиме правки не запускают свои действия
    }

    private void HubEditPreviewUp(object sender, MouseButtonEventArgs e)
    {
        if (!_hubEdit) return;
        e.Handled = true;
        var id = TileIdOf(e.OriginalSource as DependencyObject);
        if (id == null)
        {
            // плеер, PiP, пустое место — не двигаются; но пустая ячейка (на любой странице) принимает удержанную плитку
            if (_heldTile != null && TryPutOnEmpty(_heldTile, sender, e.GetPosition((IInputElement)sender)))
            {
                _layoutDirty = true;
                _heldTile = null;
                ApplyTileLayout();
                RefreshHubEditAfterMove();
            }
            return;
        }
        if (_heldTile == null) _heldTile = id;
        else if (_heldTile == id) _heldTile = null;
        else
        {
            if (_tileLayout.Swap(_heldTile, id))
            {
                _layoutDirty = true;
                ApplyTileLayout();
            }
            _heldTile = null;
        }
        RefreshHubEditAfterMove();
    }

    /// <summary>Положить удержанную плитку в пустое место под точкой: инструменты — пустая ячейка сетки, главная — свободное место плитки.</summary>
    private bool TryPutOnEmpty(string held, object page, Point p)
    {
        if (page == HubToolsPage && _hubPager.Page == 1)
        {
            int cell = ToolCellAt(p);
            if (cell < 0) return false;
            var at = _tileLayout.ToolPage[cell];
            if (at == null) return _tileLayout.MoveToTool(held, cell);
            // ячейка занята скрытой плиткой (её не видно — выглядит пустой): обмен, скрытая уезжает на место удержанной
            return at != held && IsTileHidden(at) && _tileLayout.Swap(held, at);
        }
        if (page != HubMainPage || _hubPager.Page != 0 || _tileLayout.PageOf(held) == 0) return false;
        if (EmptyMainPlaces().All(r => !r.Contains(p))) return false;
        int free = _tileLayout.FirstFreeMainCell();
        if (free >= 0) return _tileLayout.MoveToCell(held, free);
        // место занято скрытой плиткой (нет данных/устройства): она уезжает туда, откуда пришла удержанная
        var hidden = _tileLayout.Page(0).FirstOrDefault(i => !IsFixedSection(i) && TileById[i].Visibility != Visibility.Visible);
        return hidden != null && _tileLayout.Swap(held, hidden);
    }

    private bool IsTileHidden(string id) => TileById.TryGetValue(id, out var el) && el.Visibility != Visibility.Visible;

    /// <summary>Свободные места плиток на главной (в координатах HubMainPage): видимые плитки идут подряд, остальное из двух мест пустое.</summary>
    private List<Rect> EmptyMainPlaces()
    {
        var list = new List<Rect>();
        int visible = _tileLayout.Page(0).Count(i => !IsFixedSection(i) && TileById[i].Visibility == Visibility.Visible);
        var row = HubMainPage.RowDefinitions[MainCells[0].Row];
        for (int k = visible; k < 2; k++)
        {
            var c0 = HubMainPage.ColumnDefinitions[MainCells[k].Col];
            var c1 = HubMainPage.ColumnDefinitions[MainCells[k].Col + 1];
            if (c1.ActualWidth <= 0 || row.ActualHeight <= 0) continue;
            list.Add(new Rect(c0.Offset + 4, row.Offset + 2, c0.ActualWidth + c1.ActualWidth - 8, row.ActualHeight - 4));
        }
        return list;
    }

    /// <summary>Индекс ячейки страницы инструментов под точкой (5×3); -1 — вне сетки.</summary>
    private int ToolCellAt(Point p)
    {
        double w = HubToolsPage.ActualWidth, h = HubToolsPage.ActualHeight;
        if (w <= 0 || h <= 0 || p.X < 0 || p.Y < 0 || p.X >= w || p.Y >= h) return -1;
        return (int)(p.Y / (h / 3)) * HubTileLayout.ToolColumns + (int)(p.X / (w / HubTileLayout.ToolColumns));
    }

    private string? TileIdOf(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is FrameworkElement fe)
                foreach (var kv in TileById)
                    if (ReferenceEquals(kv.Value, fe)) return IsFixedSection(kv.Key) ? null : kv.Key;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    /// <summary>
    /// После переноса/обмена/выбора пунктир пересобирается сразу и ещё раз, когда оболочка закончила раскладку: сразу после перестановки
    /// плиток (они снимаются и ставятся заново) освободившиеся места иногда оставались без обводки до следующего тапа или смены страницы.
    /// </summary>
    private void RefreshHubEditAfterMove()
    {
        RefreshHubEdit();
        Dispatcher.BeginInvoke(new Action(RefreshHubEdit), System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>Подсказка и пунктир поверх плиток текущей страницы. Цвета — от цвета текста пилюли, чтобы читались на любой теме.</summary>
    private void RefreshHubEdit()
    {
        if (!_hubEdit) return;
        HubEditHint.Text = _heldTile == null
            ? "Тапните плитку, затем другую плитку или пустое место"
            : "Теперь тапните другую плитку или пустое место";
        HubEditOverlay.Children.Clear();
        HubLayer.UpdateLayout();
        var c = (Resources["IslandText"] as SolidColorBrush)?.Color ?? Colors.White;
        foreach (var id in _tileLayout.Page(_hubPager.Page).Where(i => !IsFixedSection(i)))
        {
            var el = TileById[id];
            if (el.Visibility != Visibility.Visible || el.ActualWidth <= 0) continue;
            var pt = el.TranslatePoint(new Point(0, 0), HubEditOverlay);
            bool held = id == _heldTile;
            var r = new Rectangle
            {
                Width = el.ActualWidth,
                Height = el.ActualHeight,
                RadiusX = 14,
                RadiusY = 14,
                StrokeThickness = held ? 3 : 1.5,
                Stroke = new SolidColorBrush(Color.FromArgb(held ? (byte)255 : (byte)190, c.R, c.G, c.B)),
                Fill = held ? new SolidColorBrush(Color.FromArgb(64, c.R, c.G, c.B)) : null,
            };
            if (!held) r.StrokeDashArray = new DoubleCollection { 4, 3 };
            Canvas.SetLeft(r, pt.X);
            Canvas.SetTop(r, pt.Y);
            HubEditOverlay.Children.Add(r);
        }

        // пустые места показываем всегда, пока идёт правка: на инструментах — пустые ячейки сетки, на главной — свободное место плитки
        if (_hubPager.Page == 1 && HubToolsPage.ActualWidth > 0)
        {
            double cw = HubToolsPage.ActualWidth / HubTileLayout.ToolColumns, ch = HubToolsPage.ActualHeight / 3;
            var origin = HubToolsPage.TranslatePoint(new Point(0, 0), HubEditOverlay);
            foreach (int i in _tileLayout.LooksEmptyToolCells(IsTileHidden))
            {
                AddEmptySlot(new Rect(origin.X + (i % HubTileLayout.ToolColumns) * cw + 4, origin.Y + (i / HubTileLayout.ToolColumns) * ch + 4, cw - 8, ch - 8), c);
            }
        }
        else if (_hubPager.Page == 0 && HubMainPage.ActualWidth > 0)
        {
            var origin = HubMainPage.TranslatePoint(new Point(0, 0), HubEditOverlay);
            foreach (var r in EmptyMainPlaces()) AddEmptySlot(new Rect(origin.X + r.X, origin.Y + r.Y, r.Width, r.Height), c);
        }
    }

    /// <summary>
    /// Пустое место — такой же заметный пунктир, как у плиток (раньше без удержанной плитки он был бледнее и терялся на тёмном фоне:
    /// «не обводится»); с удержанной плиткой плюс лёгкая заливка — «сюда можно».
    /// </summary>
    private void AddEmptySlot(Rect r, Color c)
    {
        var slot = new Rectangle
        {
            Width = r.Width, Height = r.Height, RadiusX = 14, RadiusY = 14, StrokeThickness = 1.5,
            Stroke = new SolidColorBrush(Color.FromArgb(190, c.R, c.G, c.B)),
            StrokeDashArray = new DoubleCollection { 4, 3 },
            Fill = new SolidColorBrush(Color.FromArgb((byte)(_heldTile != null ? 26 : 10), c.R, c.G, c.B)),
        };
        Canvas.SetLeft(slot, r.X);
        Canvas.SetTop(slot, r.Y);
        HubEditOverlay.Children.Add(slot);
    }
}
