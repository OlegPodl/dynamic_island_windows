using System;
using System.Windows;
using System.Windows.Threading;
using DynamicIsland.Core;

namespace DynamicIsland.UI;

// игровая сессия в свёрнутой пилюле: «Игра · 1 ч 20 мин» (видно по Alt+I поверх игры или на другом мониторе)
// и итог на 6 секунд после выхода. Без своего тика живой строки: обновляется на минутном тике часов
// и только пока окно видно; итог — один разовый таймер, который сам выключается.
public partial class IslandWindow
{
    private static readonly TimeSpan FinalShow = TimeSpan.FromSeconds(6);

    private GameSession? _game;
    private string? _gameFinal;
    private DispatcherTimer? _gameFinalTimer;
    private bool _gameShown;

    private bool GameLoadBlocked => _gameShown;

    internal void AttachGame(GameSession game)
    {
        _game = game;
        game.SessionStarted += (_, _) => Dispatcher.BeginInvoke(new Action(UpdateGameText));
        game.PausedChanged += _ => Dispatcher.BeginInvoke(new Action(UpdateGameText)); // alt-tab: значок паузы сразу, не на минутном тике
        game.Closed += () => Dispatcher.BeginInvoke(new Action(UpdateGameText)); // короткая сессия (<1 мин) кончилась без итога — убрать строку сразу
        game.SessionEnded += (name, total) => Dispatcher.BeginInvoke(new Action(() => ShowGameFinal(name, total)));
    }

    private void ShowGameFinal(string name, TimeSpan total)
    {
        _gameFinal = GameText.Final(name, total);
        _gameFinalTimer ??= new DispatcherTimer { Interval = FinalShow };
        _gameFinalTimer.Tick -= GameFinalTick;
        _gameFinalTimer.Tick += GameFinalTick;
        _gameFinalTimer.Stop();
        _gameFinalTimer.Start();
        UpdateGameText();
    }

    private void GameFinalTick(object? s, EventArgs e)
    {
        _gameFinalTimer?.Stop();
        _gameFinal = null;
        UpdateGameText();
    }

    private const string PauseGlyph = "\uE769"; // Segoe Fluent Icons / MDL2: Pause
    private static readonly System.Windows.Media.FontFamily PauseFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>Показать/скрыть игровую строку на месте загрузки ПК и погоды (вызывается из минутного тика и по событиям).
    /// Пока сессия идёт, игровая строка важнее счётчика непрочитанных уведомлений.</summary>
    private void UpdateGameText()
    {
        string? text = null;
        bool paused = false;
        if (!Dormant && _state == IslandState.Compact && !IsMusicPlaying)
        {
            if (_gameFinal != null) text = _gameFinal;
            else if (_game is { Active: true } g) { paused = g.Paused; text = GameText.Live(g.Name, g.Elapsed(DateTime.UtcNow)); }
        }
        bool show = text != null;
        if (show)
        {
            CompactGame.Inlines.Clear();
            if (paused)
                CompactGame.Inlines.Add(new System.Windows.Documents.Run(PauseGlyph + " ") { FontFamily = PauseFont });
            CompactGame.Inlines.Add(new System.Windows.Documents.Run(text));
        }
        CompactGame.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        CompactWeather.Visibility = _weatherShown && !show ? Visibility.Visible : Visibility.Collapsed;
        int unread = _notifService?.Count ?? 0;
        CompactBadge.Visibility = unread > 0 && !show ? Visibility.Visible : Visibility.Collapsed;
        CompactLoad.Visibility = show || unread > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (show != _gameShown)
        {
            _gameShown = show;
            UpdateLoadTimer();
        }
    }
}
