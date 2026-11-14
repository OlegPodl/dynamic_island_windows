using System;
using System.Linq;
using System.Threading;
using System.Windows;
using DynamicIsland.Core;
using DynamicIsland.Services;
using DynamicIsland.UI;

namespace DynamicIsland;

public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private TrayService? _tray;
    private MediaService? _media;
    private NotificationService? _notifications;
    private LocalApiServer? _api;
    private ClaudeStatusService? _claude;
    private AudioOutputService? _audio;
    private IslandWindow? _island;
    private SettingsWindow? _settingsWindow;

    public static AppSettings Settings { get; private set; } = new();

    /// <summary>Общая очередь: сюда будут писать все источники (медиа, уведомления, Claude).</summary>
    public static IslandQueue Queue { get; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Неожиданная ошибка в UI или забытой задаче не должна ронять пилюлю — пишем в журнал
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write($"unhandled UI exception: {args.Exception}");
            args.Handled = true;
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Write($"unobserved task exception: {args.Exception}");
            args.SetObserved();
        };

        _mutex = new Mutex(true, @"Local\DynamicIsland.SingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            Shutdown();
            return;
        }

        Settings = AppSettings.Load();
        if (Settings.AutoStart)
            AutoStartService.Sync(true); // обновит путь, если exe переместили

        _island = new IslandWindow(Queue);
        _island.ApplySettings(Settings);

        _media = new MediaService(Dispatcher);
        _island.AttachMedia(_media);

        _audio = new AudioOutputService(Dispatcher);
        _island.AttachAudio(_audio);

        _island.Show();
        _ = _media.StartAsync();

        _notifications = new NotificationService(Queue, () => Settings.ShowSystemNotifications);
        _island.AttachNotifications(_notifications);
        _ = _notifications.StartAsync();

        // Локальный API: хуки Claude Code и уведомления от своих скриптов
        _claude = new ClaudeStatusService();
        _island.AttachClaude(_claude);
        _api = new LocalApiServer();
        _api.MessageReceived += msg => Dispatcher.BeginInvoke(new Action(() => HandleApiMessage(msg)));
        _api.Start();

        _tray = new TrayService(this);
    }

    public void OpenSettings()
    {
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(Settings, ApplySettings);
        _settingsWindow.Closed += (_, _) =>
        {
            Settings.Save();
            _settingsWindow = null;
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    public void ApplySettings() => _island?.ApplySettings(Settings);

    public void ShowTestNotification() => Queue.Enqueue(new IslandItem
    {
        AppName = "Dynamic Island",
        Title = "Тестовое уведомление",
        Body = "Нажмите, чтобы открыть настройки уведомлений Windows",
        Glyph = "",
        LaunchTarget = "ms-settings:notifications",
    });

    private void HandleApiMessage(System.Text.Json.JsonElement msg)
    {
        try
        {
            var type = msg.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (type == "claude" && msg.TryGetProperty("event", out var ev))
            {
                long hwnd = msg.TryGetProperty("hwnd", out var h) && h.ValueKind == System.Text.Json.JsonValueKind.Number ? h.GetInt64() : 0;
                int[]? pids = null;
                if (msg.TryGetProperty("pids", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.Array)
                    pids = p.EnumerateArray().Where(x => x.ValueKind == System.Text.Json.JsonValueKind.Number)
                        .Select(x => x.GetInt32()).ToArray();
                _claude?.HandleHook(ev, hwnd, pids);
            }
            else if (type == "notify")
            {
                // Подпись «Скрипт · …», очистка и обрезка длин — в LocalApiMessages (покрыто тестами)
                var item = LocalApiMessages.ToNotifyItem(msg);
                if (item != null) Queue.Enqueue(item);
            }
        }
        catch (Exception ex)
        {
            Log.Write($"api message failed: {ex.Message}");
        }
    }

    public void ExitApp() => Shutdown();

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _media?.Dispose();
        _audio?.Dispose();
        _notifications?.Dispose();
        _api?.Dispose();
        if (_ownsMutex)
            _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
