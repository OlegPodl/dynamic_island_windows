using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Core;

namespace DynamicIsland.UI;

// TV-66: полка файлов. Файл перетащили на пилюлю — на полке лежит его путь; вытащить строку в другое окно — FileDrop
// того же пути (только Copy: источник ничего не удаляет). Файлы не копируем, не читаем и не открываем; пути в журнал не пишем.
public partial class IslandWindow
{
    private const double ShelfRowHeight = 44;
    private readonly FileShelf _shelf = new();
    private int _shelfRows = 1;
    private bool _shelfDraggingOut; // своя строка, брошенная на пилюлю, на полку не ложится второй раз

    // ---------- приём: файл бросили на пилюлю ----------

    private void Pill_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = !_shelfDraggingOut && e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void Pill_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_shelfDraggingOut) return;
        try
        {
            if (_shelf.Add(e.Data.GetData(DataFormats.FileDrop) as string[]) == 0) return;
            if (_state == IslandState.Notification) return; // уведомление не перебиваем; полка видна из хаба
            CancelExpandWait();
            _screens.Reset();
            _screens.Open(IslandScreen.Shelf);
            RefreshShelfList();
            GoHover();
        }
        catch (Exception ex) { Log.Write($"shelf drop failed: {ex.GetType().Name}"); }
    }

    // ---------- хаб и список ----------

    private void UpdateShelfTile()
    {
        _shelf.Prune(); // файл исчез с диска — убираем с полки
        HubShelfText.Text = FileShelf.TileText(_shelf.Items.Count);
    }

    private void HubShelf_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        try
        {
            _screens.Open(IslandScreen.Shelf);
            RefreshShelfList();
            GoHover();
        }
        catch (Exception ex) { Log.Write($"shelf open failed: {ex.GetType().Name}"); }
    }

    private void ShelfClear_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _shelf.Clear();
            RefreshShelfList();
        }
        catch (Exception ex) { Log.Write($"shelf clear failed: {ex.GetType().Name}"); }
    }

    private void RefreshShelfList()
    {
        _shelf.Prune();
        ShelfListPanel.Children.Clear();
        foreach (var path in _shelf.Items) ShelfListPanel.Children.Add(BuildShelfRow(path));
        int n = _shelf.Items.Count;
        if (n == 0)
        {
            ShelfListPanel.Children.Add(new TextBlock
            {
                Text = "Пусто: перетащите файл на пилюлю",
                FontSize = 13,
                Opacity = 0.6,
                Height = ShelfRowHeight,
                Padding = new Thickness(0, 12, 0, 0),
            });
        }
        _shelfRows = Math.Max(1, n);
        if (_screens.Current == IslandScreen.Shelf && _state == IslandState.Hover) GoHover();
    }

    private UIElement BuildShelfRow(string path)
    {
        var row = new Grid { Height = ShelfRowHeight, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, ToolTip = path };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new TextBlock
        {
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            Text = Directory.Exists(path) ? "" : "", // папка / файл
            FontSize = 16,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        var name = new TextBlock
        {
            Text = FileShelf.DisplayName(path),
            FontSize = 13,
            Opacity = 0.9,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(name, 1);
        row.Children.Add(name);

        var remove = new Button
        {
            Style = (Style)FindResource("IslandButton"),
            Content = "",
            ToolTip = "Убрать с полки",
        };
        System.Windows.Automation.AutomationProperties.SetName(remove, "Убрать с полки");
        Grid.SetColumn(remove, 2);
        remove.Click += (_, _) =>
        {
            try { _shelf.Remove(path); RefreshShelfList(); }
            catch (Exception ex) { Log.Write($"shelf remove failed: {ex.GetType().Name}"); }
        };
        row.Children.Add(remove);

        // Вытаскивание: нажали на строке и повели дальше системного порога — отдаём путь как FileDrop
        Point? down = null;
        row.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is not Button) down = e.GetPosition(row); };
        row.MouseLeftButtonUp += (_, e) => { down = null; e.Handled = true; };
        row.MouseMove += (_, e) =>
        {
            if (down is not { } d || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(row);
            if (!ShelfDrag.Exceeded(d, p, SystemParameters.MinimumHorizontalDragDistance, SystemParameters.MinimumVerticalDragDistance)) return;
            down = null;
            StartShelfDrag(row, path);
        };
        return row;
    }

    private void StartShelfDrag(DependencyObject source, string path)
    {
        if (!FileShelf.PathExists(path)) { RefreshShelfList(); return; }
        _shelfDraggingOut = true;
        try
        {
            DragDrop.DoDragDrop(source, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy);
        }
        catch (Exception ex) { Log.Write($"shelf drag failed: {ex.GetType().Name}"); }
        finally { _shelfDraggingOut = false; }
    }
}

/// <summary>Порог начала перетаскивания (чистая функция — покрыта тестом).</summary>
internal static class ShelfDrag
{
    public static bool Exceeded(Point down, Point now, double minX, double minY) =>
        Math.Abs(now.X - down.X) >= minX || Math.Abs(now.Y - down.Y) >= minY;
}
