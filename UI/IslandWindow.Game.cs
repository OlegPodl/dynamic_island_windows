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

    /// <summary>Показать/скрыть игровую строку на месте загрузки ПК и погоды (вызывается из минутного тика и по событиям).</summary>
    private void UpdateGameText()
    {
        string? text = null;
        if (!Dormant && _state == IslandState.Compact && !IsMusicPlaying && (_notifService?.Count ?? 0) == 0)
        {
            if (_gameFinal != null) text = _gameFinal;
            else if (_game is { Active: true } g) text = GameText.Live(g.Name, g.Elapsed(DateTime.UtcNow), g.Paused);
        }
        bool show = text != null;
        if (show) CompactGame.Text = text;
        CompactGame.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        CompactWeather.Visibility = _weatherShown && !show ? Visibility.Visible : Visibility.Collapsed;
        CompactLoad.Visibility = show || (_notifService?.Count ?? 0) > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (show != _gameShown)
        {
            _gameShown = show;
            UpdateLoadTimer();
        }
    }
}
