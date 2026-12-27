using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Core;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace DynamicIsland.Services;

/// <summary>Одно уведомление из центра уведомлений Windows.</summary>
public sealed class NotificationEntry
{
    public required uint Id { get; init; }
    public required string AppId { get; init; }
    public required string AppName { get; init; }
    public required string Title { get; init; }
    public string? Body { get; init; }
    public ImageSource? Icon { get; init; }
    public DateTimeOffset Time { get; init; }
}

/// <summary>
/// Перехватывает уведомления всех приложений через UserNotificationListener и кладёт их в очередь пилюли.
/// Нужна идентичность пакета (register-package.ps1) и разрешение пользователя.
/// </summary>
public sealed class NotificationService : IDisposable
{
    private volatile bool _eventWorks;

    /// <summary>Коды подтверждения из показанных уведомлений (null — выключено).</summary>
    public OtpService? Otp { get; set; }

    /// <summary>Последние уведомления для хаба (память, коды замаскированы).</summary>
    public NotificationHistory? History { get; set; }
    /// <summary>Environment.TickCount64 последнего события NotificationChanged (монотонные мс).</summary>
    private long _lastEventMs;

    private readonly IslandQueue _queue;
    private readonly Func<bool> _isEnabled;
    private readonly HashSet<uint> _seen = new();
    private readonly object _lock = new();
    private readonly Dictionary<string, ImageSource?> _logoCache = new();

    private UserNotificationListener? _listener;
    private DispatcherTimer? _pollTimer;
    private bool _polling;
    private bool _pollAgain;
    private System.Windows.Threading.Dispatcher? _dispatcher;
    private bool _eventSubscribed;

    /// <summary>Сколько уведомлений сейчас лежит в центре уведомлений. Меняется в UI-потоке.</summary>
    public int Count { get; private set; }

    /// <summary>Вызывается в UI-потоке.</summary>
    public event Action<int>? CountChanged;

    public bool IsAvailable => _listener != null;

    /// <summary>Отключено ли приложение пользователем (проверяется до разбора уведомления). Задаёт App.</summary>
    public Func<string, bool>? IsAppMuted { get; set; }

    /// <summary>Тишина (Pomodoro): true — уведомление подавлено и посчитано (id, имя). Задаёт App.</summary>
    public Func<string, string, bool>? IsQuiet { get; set; }

    /// <summary>Приложение прислало уведомление: id и имя (для списка в настройках). Зовётся не в UI-потоке.</summary>
    public Action<string, string>? AppSeen { get; set; }

    public NotificationService(IslandQueue queue, Func<bool> isEnabled)
    {
        _queue = queue;
        _isEnabled = isEnabled;
    }

    /// <summary>Вызывать из UI-потока: запрос доступа показывает системный диалог.</summary>
    public async Task StartAsync()
    {
        if (!HasPackageIdentity())
        {
            _queue.Enqueue(new IslandItem
            {
                AppName = "Dynamic Island",
                Title = "Системные уведомления выключены",
                Body = "Запустите register-package.ps1 (см. README)",
                Glyph = "",
                Duration = TimeSpan.FromSeconds(6),
            });
            return;
        }

        try
        {
            var listener = UserNotificationListener.Current;
            var access = await listener.RequestAccessAsync();
            if (access != UserNotificationListenerAccessStatus.Allowed)
            {
                _queue.Enqueue(new IslandItem
                {
                    AppName = "Dynamic Island",
                    Title = "Нет доступа к уведомлениям",
                    Body = "Нажмите, чтобы разрешить в параметрах Windows",
                    Glyph = "",
                    LaunchTarget = "ms-settings:privacy-notifications",
                    Duration = TimeSpan.FromSeconds(8),
                });
                return;
            }
            _listener = listener;
            _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;

            // То, что уже лежит в центре уведомлений, не показываем
            var existing = await listener.GetNotificationsAsync(NotificationKinds.Toast);
            lock (_lock)
                foreach (var n in existing) _seen.Add(n.Id);
            SetCount(existing.Count);

            // Событие у desktop-приложений работает не на всех сборках Windows (может молча не приходить),
            // поэтому, пока оно не пришло ни разу, опрашиваем раз в 2 с. Дубли отсекаются по Id.
            try
            {
                listener.NotificationChanged += OnNotificationChanged;
                _eventSubscribed = true;
                Log.Write("notif: event subscribed");
            }
            catch (Exception ex)
            {
                Log.Write($"notif: event not supported ({ex.Message}), polling only");
            }
            StartPolling();
        }
        catch (Exception ex)
        {
            Log.Write($"notif: listener failed ({ex.Message})");
        }
    }

    // ---------- действия ----------

    /// <summary>Последние уведомления из центра уведомлений, новые первыми.</summary>
    public async Task<IReadOnlyList<NotificationEntry>> GetRecentAsync(int max)
    {
        var listener = _listener;
        if (listener == null) return Array.Empty<NotificationEntry>();
        try
        {
            var list = await listener.GetNotificationsAsync(NotificationKinds.Toast);
            SetCount(list.Count);
            var result = new List<NotificationEntry>();
            foreach (var n in list.OrderByDescending(n => n.CreationTime).Take(max))
                result.Add(await ToEntryAsync(n));
            return result;
        }
        catch (Exception ex)
        {
            Log.Write($"notif: list failed ({ex.Message})");
            return Array.Empty<NotificationEntry>();
        }
    }

    /// <summary>Как клик по уведомлению в Windows: открывает нужное место приложения и убирает уведомление.</summary>
    public void Open(NotificationEntry e)
    {
        bool activated = false;
        try
        {
            activated = NotificationActivator.TryActivate(e.Id, e.AppId, e.Title);
        }
        catch (Exception ex)
        {
            Log.Write($"activate {e.Id} crashed: {ex.Message}");
        }

        if (!activated)
            AppLauncher.Open(e.AppId, null, allowLaunch: true);

        Dismiss(e.Id);
    }

    public void Dismiss(uint id)
    {
        try
        {
            _listener?.RemoveNotification(id);
            SetCount(Math.Max(0, Count - 1));
        }
        catch (Exception ex)
        {
            Log.Write($"notif: remove failed ({ex.Message})");
        }
    }

    public void ClearAll()
    {
        try
        {
            _listener?.ClearNotifications();
            SetCount(0);
        }
        catch (Exception ex)
        {
            Log.Write($"notif: clear failed ({ex.Message})");
        }
    }

    // ---------- получение ----------

    private void OnNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
    {
        _eventWorks = true;
        Interlocked.Exchange(ref _lastEventMs, Environment.TickCount64);
        if (args.ChangeKind == UserNotificationChangedKind.Added)
        {
            try
            {
                var n = sender.GetNotification(args.UserNotificationId);
                if (n != null) _ = HandleAsync(n);
            }
            catch (Exception ex)
            {
                Log.Write($"notif event failed: {ex.Message}");
            }
        }
        // Счётчик (уведомление добавили или убрали в самой Windows) и пропущенное — пересчёт по событию,
        // а не по таймеру: в простое пилюля не просыпается
        _dispatcher?.BeginInvoke(new Action(() => _ = PollAsync(fromTimer: false)));
    }

    private void StartPolling()
    {
        _pollTimer = new DispatcherTimer { Interval = NotificationPolling.TimerInterval(eventWorks: false) };
        _pollTimer.Tick += async (_, _) => await PollAsync(fromTimer: true);
        _pollTimer.Start();
    }

    /// <summary>
    /// Сверка с центром уведомлений: по событию; по таймеру раз в 2 с, пока событие не подтвердилось,
    /// затем страховочно раз в 5 мин и только если событий не было 5 мин (см. NotificationPolling).
    /// </summary>
    private async Task PollAsync(bool fromTimer = false)
    {
        var listener = _listener;
        if (listener == null) return;
        bool eventWorks = _eventWorks;
        long sinceEventMs = Environment.TickCount64 - Interlocked.Read(ref _lastEventMs);
        if (!NotificationPolling.ShouldReconcile(fromTimer, eventWorks, TimeSpan.FromMilliseconds(sinceEventMs)))
            return; // событие было недавно — оно и так всё сверило, WinRT не трогаем
        if (_polling)
        {
            _pollAgain = true; // событие пришло во время сверки — сверим ещё раз, чтобы счётчик не отстал
            return;
        }
        _polling = true;
        try
        {
            var startedUtc = DateTime.UtcNow;
            var list = await listener.GetNotificationsAsync(NotificationKinds.Toast);
            int oldCount = Count;
            SetCount(list.Count);

            var current = new HashSet<uint>(list.Select(n => n.Id));
            try { History?.Retain(current, startedUtc); } catch (Exception ex) { Log.Write("history retain failed: " + ex.GetType().Name); }
            List<UserNotification> fresh;
            lock (_lock)
            {
                fresh = list.Where(n => !_seen.Contains(n.Id)).ToList();
                _seen.IntersectWith(current); // забываем удалённые, чтобы множество не росло
            }
            if (NotificationPolling.IsMissedEvent(fromTimer, eventWorks, fresh.Count, oldCount, list.Count))
                Log.Write($"notif: missed event — safety check found {fresh.Count} new, count {oldCount} -> {list.Count}");
            foreach (var n in fresh.OrderBy(n => n.CreationTime))
                await HandleAsync(n);

            var interval = NotificationPolling.TimerInterval(_eventWorks);
            if (_pollTimer != null && _pollTimer.Interval != interval)
            {
                _pollTimer.Interval = interval;
                Log.Write($"notif: event works, safety check every {interval.TotalMinutes:F0} min");
            }
        }
        catch (Exception ex)
        {
            Log.Write($"notif poll failed: {ex.Message}");
        }
        finally
        {
            _polling = false;
            if (_pollAgain)
            {
                _pollAgain = false;
                _dispatcher?.BeginInvoke(new Action(() => _ = PollAsync(fromTimer: false)));
            }
        }
    }

    private async Task HandleAsync(UserNotification n)
    {
        lock (_lock)
        {
            if (!_seen.Add(n.Id)) return;
        }
        if (!_isEnabled()) return;

        string seenId = "", seenName = "";
        try { seenId = n.AppInfo?.AppUserModelId ?? ""; seenName = n.AppInfo?.DisplayInfo?.DisplayName ?? ""; } catch { }
        seenName = SafeText.Clean(seenName, SafeText.MaxAppName);
        seenId = SafeText.Clean(seenId, SafeText.MaxAppId); // чужие строки: без управляющих символов и ограниченной длины — в журнал и настройки
        try { if (seenId.Length > 0) AppSeen?.Invoke(seenId, seenName); } catch { }
        bool muted = false;
        try { muted = seenId.Length > 0 && IsAppMuted?.Invoke(seenId) == true; } catch { }
        if (muted)
        {
            Log.Write($"notif {n.Id}: muted app {seenId}"); // содержимое не пишем и не разбираем
            return;
        }

        bool quiet = false;
        try { quiet = IsQuiet?.Invoke(seenId, seenName) == true; } catch { } // и без id: иначе такое уведомление пробивало бы тишину
        if (quiet)
        {
            Log.Write($"notif {n.Id}: quiet app {(seenId.Length > 0 ? seenId : "(no id)")}"); // тишина Pomodoro: текст не разбираем и не пишем
            return;
        }

        var entry = await ToEntryAsync(n);
        Log.Write(NotificationPolicy.SeenLine(n.Id, entry.AppName, entry.AppId));
        try { Otp?.Consider(entry.AppName, entry.Title, entry.Body); } catch (Exception ex) { Log.Write("otp failed: " + ex.GetType().Name); }
        try { History?.Add(entry.AppName, entry.Title, entry.Body, n.Id, entry.AppId); } catch (Exception ex) { Log.Write("history failed: " + ex.GetType().Name); }

        _queue.Enqueue(new IslandItem
        {
            AppName = entry.AppName,
            Title = entry.Title,
            Body = entry.Body,
            Icon = entry.Icon,
            Glyph = "",
            SourceId = n.Id,
            MergeKey = entry.AppId + "\n" + entry.Title, // повторы одного отправителя склеиваются в одно «×N»
            OnClick = () => Open(entry),
        });
    }

    private async Task<NotificationEntry> ToEntryAsync(UserNotification n)
    {
        string appName = "", appId = "";
        try
        {
            appName = n.AppInfo?.DisplayInfo?.DisplayName ?? "";
            appId = n.AppInfo?.AppUserModelId ?? "";
        }
        catch
        {
            // у некоторых приложений AppInfo недоступен
        }

        List<string> texts;
        try
        {
            var binding = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            texts = binding?.GetTextElements().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList()
                    ?? new List<string>();
        }
        catch
        {
            texts = new List<string>();
        }

        var shown = NotificationText.Build(appName, texts);
        return new NotificationEntry
        {
            Id = n.Id,
            AppId = appId,
            AppName = shown.AppName,
            Title = shown.Title,
            Body = shown.Body,
            Icon = await GetLogoAsync(n, appId),
            Time = n.CreationTime,
        };
    }

    private async Task<ImageSource?> GetLogoAsync(UserNotification n, string appId)
    {
        lock (_logoCache)
        {
            if (_logoCache.TryGetValue(appId, out var cached)) return cached;
        }

        ImageSource? image = null;
        try
        {
            var reference = n.AppInfo?.DisplayInfo?.GetLogo(new global::Windows.Foundation.Size(64, 64));
            if (reference != null)
            {
                using var ras = await reference.OpenReadAsync();
                using var stream = ras.AsStreamForRead();
                var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                ms.Position = 0;

                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 64;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze(); // создаётся не обязательно в UI-потоке
                image = bmp;
            }
        }
        catch
        {
            image = null;
        }

        lock (_logoCache) _logoCache[appId] = image;
        return image;
    }

    private void SetCount(int count)
    {
        if (count == Count) return;
        Count = count;
        CountChanged?.Invoke(count);
    }

    // ---------- идентичность пакета ----------

    private const int APPMODEL_ERROR_NO_PACKAGE = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, IntPtr packageFullName);

    public static bool HasPackageIdentity()
    {
        int len = 0;
        return GetCurrentPackageFullName(ref len, IntPtr.Zero) != APPMODEL_ERROR_NO_PACKAGE;
    }

    public void Dispose()
    {
        _pollTimer?.Stop();
        if (_eventSubscribed && _listener != null)
        {
            try { _listener.NotificationChanged -= OnNotificationChanged; } catch { }
        }
    }
}

/// <summary>
/// Расписание сверки с центром уведомлений (чистая логика — покрыта тестами).
/// Пока событие NotificationChanged не пришло ни разу, неизвестно, работает ли оно без пакета на этой сборке
/// Windows, поэтому опрос раз в 2 с. Пришло — новые уведомления и удаления приходят событием, а таймер остаётся
/// страховкой раз в 5 мин на случай, если Windows перестанет слать событие. Страховка сверяет, только если
/// событий не было 5 мин, и пишет «missed event», когда находит расхождение (видно, нужна ли она вообще).
/// </summary>
internal static class NotificationPolling
{
    public static readonly TimeSpan FastInterval = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan SafetyInterval = TimeSpan.FromMinutes(5);

    public static TimeSpan TimerInterval(bool eventWorks) => eventWorks ? SafetyInterval : FastInterval;

    /// <summary>Сверка по событию — всегда; по таймеру после подтверждения события — только если событий не было SafetyInterval.</summary>
    public static bool ShouldReconcile(bool fromTimer, bool eventWorks, TimeSpan sinceLastEvent) =>
        !fromTimer || !eventWorks || sinceLastEvent >= SafetyInterval;

    /// <summary>Страховка нашла то, что должно было прийти событием.</summary>
    public static bool IsMissedEvent(bool fromTimer, bool eventWorks, int freshCount, int oldCount, int newCount) =>
        fromTimer && eventWorks && (freshCount > 0 || oldCount != newCount);
}

/// <summary>
/// Что показать из системного уведомления (чистая логика — покрыта тестами). Текст пишет приложение-отправитель,
/// поэтому та же очистка, что у API: bidi, zero-width, U+2028, обрезка по длине (L4).
/// </summary>
internal static class NotificationText
{
    public static (string AppName, string Title, string? Body) Build(string appName, IReadOnlyList<string> texts)
    {
        var app = LocalApiMessages.Clean(appName, LocalApiMessages.MaxAppLength, keepNewLines: false);
        var title = LocalApiMessages.Clean(texts.Count > 0 ? texts[0] : appName, LocalApiMessages.MaxTitleLength, keepNewLines: false);
        string? body = texts.Count > 1
            ? LocalApiMessages.Clean(string.Join(" ", texts.Skip(1)), LocalApiMessages.MaxBodyLength, keepNewLines: true)
            : null;
        return (app, title, string.IsNullOrEmpty(body) ? null : body);
    }
}
