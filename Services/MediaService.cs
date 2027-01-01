using System;
using DynamicIsland.Core;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace DynamicIsland.Services;

/// <summary>Снимок одного источника медиа. Создаётся в UI-потоке.</summary>
public sealed class MediaSnapshot
{
    /// <summary>Уникальный ключ сессии: у одного приложения (например, двух окон Chrome) их может быть несколько.</summary>
    public required string Key { get; init; }
    public required string AppId { get; init; }
    public required string AppName { get; init; }
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public ImageSource? Cover { get; init; }
    public bool IsPlaying { get; init; }
    public bool CanPrevious { get; init; }
    public bool CanNext { get; init; }
    public bool CanPlayPause { get; init; }

    /// <summary>Позиция в треке; null — длина неизвестна (прямой эфир) или источник её не отдаёт.</summary>
    public TrackProgress? Progress { get; init; }

    public string TrackKey => $"{Key}|{Title}|{Artist}";
}

/// <summary>
/// Читает все источники «Сейчас играет» через системный API медиа Windows.
/// Работает по событиям, без опроса. Источники упорядочены по тому, когда с ними последний раз что-то происходило.
/// </summary>
public sealed class MediaService : IDisposable
{
    private const int MaxSessions = 8;

    private readonly Dispatcher _dispatcher;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<GlobalSystemMediaTransportControlsSession> _subscribed = new();
    private readonly Dictionary<string, string> _appNames = new();

    // Доступны только внутри RefreshAsync (под _gate)
    private readonly Dictionary<string, DateTime> _lastActive = new();
    private readonly Dictionary<string, string> _lastTrackKey = new();
    private readonly Dictionary<string, (string Key, byte[]? Bytes)> _covers = new();

    // Доступны только в UI-потоке
    private readonly Dictionary<string, (byte[] Bytes, ImageSource Image)> _coverImages = new();

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private volatile Dictionary<string, GlobalSystemMediaTransportControlsSession> _sessionsByKey = new();
    private int _refreshQueued;

    /// <summary>Вызывается в UI-потоке. Аргумент — главный источник (или null, если источников нет).</summary>
    public event Action<MediaSnapshot?>? Changed;

    /// <summary>Главный источник: тот, что играет, или тот, что играл последним.</summary>
    public MediaSnapshot? Current { get; private set; }

    /// <summary>Все источники, самый свежий первым. Current == Sessions[0].</summary>
    public IReadOnlyList<MediaSnapshot> Sessions { get; private set; } = Array.Empty<MediaSnapshot>();

    public MediaService(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.SessionsChanged += OnSessionsChanged;
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            Resubscribe();
            QueueRefresh();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Media API unavailable: {ex}");
        }
    }

    // ---------- команды (key == null — главный источник) ----------

    public Task TogglePlayPauseAsync(string? key = null) => Run(key, s => s.TryTogglePlayPauseAsync());
    public Task NextAsync(string? key = null) => Run(key, s => s.TrySkipNextAsync());
    public Task PreviousAsync(string? key = null) => Run(key, s => s.TrySkipPreviousAsync());

    /// <summary>
    /// Перемотка на абсолютную позицию по часам трека. Принимает только Start..End и только если источник разрешает
    /// перемотку: чужое приложение не получит позицию вне трека. false — не перематывали.
    /// </summary>
    public async Task<bool> SeekAsync(string? key, TimeSpan absolutePosition)
    {
        key ??= Current?.Key;
        if (key == null || !_sessionsByKey.TryGetValue(key, out var session)) return false;
        var progress = Sessions.FirstOrDefault(x => x.Key == key)?.Progress;
        if (!TimelineGuard.IsSeekAllowed(progress, absolutePosition)) return false;
        try
        {
            bool ok = await session.TryChangePlaybackPositionAsync(absolutePosition.Ticks);
            if (ok) QueueRefresh(); // свежая позиция вместо старой экстраполяции
            return ok;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return false;
        }
    }

    private async Task Run(string? key, Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> command)
    {
        key ??= Current?.Key;
        if (key == null || !_sessionsByKey.TryGetValue(key, out var session)) return;
        try { await command(session); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    // ---------- подписки ----------

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        Resubscribe();
        QueueRefresh();
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) =>
        QueueRefresh();

    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) =>
        QueueRefresh();

    private void OnPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) =>
        QueueRefresh();

    private void Resubscribe()
    {
        lock (_subscribed)
        {
            foreach (var s in _subscribed)
            {
                s.PlaybackInfoChanged -= OnPlaybackChanged;
                s.MediaPropertiesChanged -= OnPropertiesChanged;
            }
            _subscribed.Clear();

            if (_manager == null) return;
            foreach (var s in _manager.GetSessions())
            {
                s.PlaybackInfoChanged += OnPlaybackChanged;
                s.MediaPropertiesChanged += OnPropertiesChanged;
                _subscribed.Add(s);
            }
        }
    }

    private readonly PropsRetry _propsRetry = new();
    private int _retryQueued;

    /// <summary>Один повтор чтения через PropsRetry.Delay; не больше одного ожидающего.</summary>
    private void QueueRetry()
    {
        if (Interlocked.Exchange(ref _retryQueued, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(PropsRetry.Delay);
            Interlocked.Exchange(ref _retryQueued, 0);
            QueueRefresh();
        });
    }

    /// <summary>События приходят пачками, поэтому собираем их в одно обновление.</summary>
    private void QueueRefresh()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 1)
            return;

        _ = Task.Run(async () =>
        {
            await Task.Delay(150);
            Interlocked.Exchange(ref _refreshQueued, 0);
            await _gate.WaitAsync();
            try { await RefreshAsync(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            finally { _gate.Release(); }
        });
    }

    // ---------- чтение состояния ----------

    private async Task RefreshAsync()
    {
        var manager = _manager;
        if (manager == null) return;

        string? systemCurrentId = null;
        try { systemCurrentId = manager.GetCurrentSession()?.SourceAppUserModelId; } catch { }

        var byKey = new Dictionary<string, GlobalSystemMediaTransportControlsSession>();
        var perApp = new Dictionary<string, int>();
        var raws = new List<RawMedia>();
        foreach (var session in manager.GetSessions().Take(MaxSessions))
        {
            string appId;
            try { appId = session.SourceAppUserModelId ?? ""; } catch { continue; }
            if (BenchMode.DemoOn && !appId.Contains("DemoPlayer", StringComparison.OrdinalIgnoreCase)) continue; // TV-179: на демо-стенде только демо-плеер, чужая музыка в кадр не попадает

            // У одного приложения может быть несколько сессий (два окна браузера):
            // различаем их по порядковому номеру внутри приложения
            perApp.TryGetValue(appId, out int n);
            perApp[appId] = n + 1;
            var key = n == 0 ? appId : $"{appId}#{n}";

            var raw = await ReadSessionAsync(session, key, appId);
            if (raw == null) continue;
            raws.Add(raw);
            byKey[key] = session;
        }
        _sessionsByKey = byKey;

        // Обновляем «когда последний раз было активно»
        var now = DateTime.UtcNow;
        foreach (var r in raws)
        {
            bool known = _lastActive.ContainsKey(r.Key);
            bool trackChanged = _lastTrackKey.TryGetValue(r.Key, out var prevKey) && prevKey != r.TrackKey;
            if (r.IsPlaying || trackChanged)
                _lastActive[r.Key] = now;
            else if (!known)
                _lastActive[r.Key] = r.Key == systemCurrentId ? now.AddSeconds(-1) : DateTime.MinValue;
            _lastTrackKey[r.Key] = r.TrackKey;
        }

        // Забываем закрытые источники
        foreach (var gone in _lastActive.Keys.Where(k => !byKey.ContainsKey(k)).ToList())
        {
            _lastActive.Remove(gone);
            _lastTrackKey.Remove(gone);
            _covers.Remove(gone);
        }

        var ordered = raws
            .OrderByDescending(r => r.IsPlaying)
            .ThenByDescending(r => _lastActive[r.Key])
            .ToList();

        Publish(ordered);
    }

    private async Task<RawMedia?> ReadSessionAsync(GlobalSystemMediaTransportControlsSession session, string sessionKey, string appId)
    {
        try
        {
            var info = SafeCall.Try("GetPlaybackInfo", appId, () => session.GetPlaybackInfo(), Log.Write);
            var props = await SafeCall.TryAsync("TryGetMediaProperties", appId, async () => await session.TryGetMediaPropertiesAsync(), Log.Write);
            if (props == null) { if (_propsRetry.TryClaim(sessionKey)) QueueRetry(); }
            else _propsRetry.Clear(sessionKey);
            // Название и исполнителя отдаёт любое приложение-плеер — та же очистка, что у API (L4)
            var title = CleanTrackText(props?.Title);
            var artist = CleanTrackText(props?.Artist);
            if (string.IsNullOrEmpty(artist))
                artist = CleanTrackText(props?.AlbumArtist);

            // Обложку читаем только при смене трека (или если раньше её не было)
            var trackKey = $"{sessionKey}|{title}|{artist}";
            if (!_covers.TryGetValue(sessionKey, out var cover) || cover.Key != trackKey || cover.Bytes == null)
            {
                cover = (trackKey, await ReadThumbnailAsync(props?.Thumbnail));
                _covers[sessionKey] = cover;
            }

            var controls = info?.Controls;
            bool playing = info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var tl = SafeCall.Try("GetTimelineProperties", appId, () => session.GetTimelineProperties(), Log.Write);
            var progress = tl == null ? null : TimelineGuard.Build(tl.StartTime, tl.EndTime, tl.Position, tl.LastUpdatedTime,
                playing, controls?.IsPlaybackPositionEnabled ?? false);
            return new RawMedia(
                sessionKey,
                appId,
                GetAppName(appId),
                title,
                artist,
                cover.Bytes,
                playing,
                controls?.IsPreviousEnabled ?? false,
                controls?.IsNextEnabled ?? false,
                controls?.IsPlayPauseToggleEnabled ?? controls?.IsPlayEnabled ?? false,
                progress);
        }
        catch
        {
            return null; // источник мог закрыться прямо во время чтения
        }
    }

    internal const int MaxCoverBytes = 5 * 1024 * 1024;

    internal static string CleanTrackText(string? s) =>
        LocalApiMessages.Clean(s, LocalApiMessages.MaxTitleLength, keepNewLines: false);

    private static async Task<byte[]?> ReadThumbnailAsync(IRandomAccessStreamReference? thumb)
    {
        if (thumb == null) return null;
        try
        {
            using var ras = await thumb.OpenReadAsync();
            // Обложку отдаёт любое приложение-плеер: без лимита сотни МБ осели бы в памяти пилюли (L3)
            if (ras.Size > (ulong)MaxCoverBytes)
            {
                Log.Write($"media: cover {ras.Size} bytes > {MaxCoverBytes}, skipped");
                return null;
            }
            using var stream = ras.AsStreamForRead();
            // Size может быть неизвестен (0) или не соответствовать потоку — читаем не больше лимита
            var bytes = await LimitedRead.ReadAsync(stream, MaxCoverBytes);
            if (bytes == null) Log.Write($"media: cover stream > {MaxCoverBytes} bytes, skipped");
            return bytes is { Length: > 0 } ? bytes : null;
        }
        catch
        {
            return null;
        }
    }

    private string GetAppName(string appId)
    {
        lock (_appNames)
        {
            if (_appNames.TryGetValue(appId, out var cached))
                return cached;
        }

        var name = AppLauncher.GetFriendlyName(appId);
        lock (_appNames)
            _appNames[appId] = name;
        return name;
    }

    private sealed record RawMedia(string Key, string AppId, string AppName, string Title, string Artist, byte[]? Cover,
        bool IsPlaying, bool CanPrevious, bool CanNext, bool CanPlayPause, TrackProgress? Progress)
    {
        public string TrackKey => $"{Key}|{Title}|{Artist}";
    }

    private void Publish(List<RawMedia> raws)
    {
        _dispatcher.BeginInvoke(new Action(() =>
        {
            Sessions = raws.Select(r => new MediaSnapshot
            {
                Key = r.Key,
                AppId = r.AppId,
                AppName = r.AppName,
                Title = r.Title,
                Artist = r.Artist,
                Cover = GetCoverImage(r.Key, r.Cover),
                IsPlaying = r.IsPlaying,
                CanPrevious = r.CanPrevious,
                CanNext = r.CanNext,
                CanPlayPause = r.CanPlayPause,
                Progress = r.Progress,
            }).ToList();

            foreach (var gone in _coverImages.Keys.Where(k => raws.All(r => r.Key != k)).ToList())
                _coverImages.Remove(gone);

            Current = Sessions.Count > 0 ? Sessions[0] : null;
            Changed?.Invoke(Current);
        }));
    }

    /// <summary>Декодируем картинку один раз на трек и сразу в маленьком размере.</summary>
    private ImageSource? GetCoverImage(string key, byte[]? bytes)
    {
        if (bytes == null) return null;
        if (_coverImages.TryGetValue(key, out var cached) && ReferenceEquals(cached.Bytes, bytes))
            return cached.Image;

        try
        {
            var bmp = DecodeCover(bytes);
            if (bmp == null) return null;
            _coverImages[key] = (bytes, bmp);
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    internal const int MaxCoverSide = 4096;
    internal const int CoverDecodeSide = 128;

    /// <summary>Декод обложки: размеры из заголовка до декода, масштаб по большей стороне (1x4096 не раздувается вширь). null — слишком большая или битая.</summary>
    internal static BitmapImage? DecodeCover(byte[] bytes)
    {
        if (!TryCoverSize(bytes, out int w, out int h)) return null;
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        if (w >= h) bmp.DecodePixelWidth = Math.Min(CoverDecodeSide, w);
        else bmp.DecodePixelHeight = Math.Min(CoverDecodeSide, h);
        bmp.StreamSource = new MemoryStream(bytes);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Обложка не больше 4096 px по стороне; размеры берутся из заголовка без декода пикселей.</summary>
    internal static bool CoverSizeAllowed(byte[] bytes) => TryCoverSize(bytes, out _, out _);

    internal static bool TryCoverSize(byte[] bytes, out int w, out int h)
    {
        w = h = 0;
        if (bytes.Length == 0 || bytes.Length > MaxCoverBytes) return false;
        try
        {
            using var ms = new MemoryStream(bytes);
            var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            if (dec.Frames.Count == 0) return false;
            var f = dec.Frames[0];
            w = f.PixelWidth; h = f.PixelHeight;
            return w is > 0 and <= MaxCoverSide && h is > 0 and <= MaxCoverSide;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        if (_manager != null)
        {
            _manager.SessionsChanged -= OnSessionsChanged;
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
        }
        lock (_subscribed)
        {
            foreach (var s in _subscribed)
            {
                s.PlaybackInfoChanged -= OnPlaybackChanged;
                s.MediaPropertiesChanged -= OnPropertiesChanged;
            }
            _subscribed.Clear();
        }
    }
}
