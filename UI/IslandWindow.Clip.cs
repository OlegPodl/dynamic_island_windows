using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// история буфера обмена в раскрытой пилюле. Записи берём у ClipboardHistoryService; текст записей не логируем.
// Copy(id) вызывается ТОЛЬКО из клика пользователя по строке. Вставляет пользователь сам (Ctrl+V).
public partial class IslandWindow
{
    private const double ClipRowHeight = 44;
    private const int ClipMaxRows = 6;
    private const double ClipButtonExtraWidth = 36;
    private ClipboardHistoryService? _clip;
    private int _clipRows = 1;

    internal void AttachClip(ClipboardHistoryService clip)
    {
        _clip = clip;
        clip.Changed += OnClipChanged;
    }

    private bool ClipAvailable => _clip is { Enabled: true };

    private void UpdateClipButtons()
    {
        // Плитка остаётся на месте (Hidden), чтобы раскладка хаба не прыгала; счётчик — только число, содержимое на экран не выводим
        HubClipTile.Visibility = ClipAvailable ? Visibility.Visible : Visibility.Hidden;
        int n = _clip?.Items.Count ?? 0;
        HubClipCount.Text = HubView.RecordsText(n);
        RenderHubClip();
    }

    private void OnClipChanged()
    {
        try
        {
            if (_screens.Current == IslandScreen.ClipList && _state == IslandState.Hover) RefreshClipList();
            else if (_screens.Current == IslandScreen.Main && _state == IslandState.Hover) UpdateClipButtons();
        }
        catch (Exception ex) { Log.Write($"clip list failed: {ex.GetType().Name}"); }
    }

    private void Clip_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _screens.Open(IslandScreen.ClipList);
            RefreshClipList();
        }
        catch (Exception ex) { Log.Write($"clip open failed: {ex.GetType().Name}"); }
    }

    private void ClipClear_Click(object sender, RoutedEventArgs e)
    {
        try { _clip?.Clear(); }
        catch (Exception ex) { Log.Write($"clip clear failed: {ex.GetType().Name}"); }
    }

    private void RefreshClipList()
    {
        ClipListPanel.Children.Clear();
        var items = _clip?.Items;
        int n = 0;
        if (items != null)
            foreach (var entry in items)
            {
                if (n++ >= ClipMaxRows) break;
                ClipListPanel.Children.Add(BuildClipRow(entry));
            }
        if (n == 0)
        {
            ClipListPanel.Children.Add(new TextBlock
            {
                Text = "Пока пусто: скопируйте текст",
                FontSize = 13,
                Opacity = 0.6,
                Height = ClipRowHeight,
                Padding = new Thickness(0, 12, 0, 0),
            });
        }
        _clipRows = Math.Max(1, Math.Min(n, ClipMaxRows));
        if (_screens.Current == IslandScreen.ClipList && _state == IslandState.Hover) GoHover();
    }

    private UIElement BuildClipRow(ClipEntry entry)
    {
        var row = new Grid { Height = ClipRowHeight, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new TextBlock
        {
            Text = entry.Preview,
            FontSize = 13,
            Opacity = 0.9,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = "Скопировать в буфер",
        });

        var remove = new Button
        {
            Style = (Style)FindResource("IslandButton"),
            Content = "",
            ToolTip = "Убрать из истории",
        };
        System.Windows.Automation.AutomationProperties.SetName(remove, "Убрать из истории");
        Grid.SetColumn(remove, 1);
        long id = entry.Id;
        remove.Click += (_, _) =>
        {
            try { _clip?.Remove(id); }
            catch (Exception ex) { Log.Write($"clip remove failed: {ex.GetType().Name}"); }
        };
        row.Children.Add(remove);

        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            try
            {
                // Единственное место, где запись кладётся в буфер: явный клик пользователя
                if (_clip?.Copy(id) == true)
                {
                    _screens.Reset();
                    GoHover();
                }
            }
            catch (Exception ex) { Log.Write($"clip copy failed: {ex.GetType().Name}"); }
        };
        return row;
    }
}
