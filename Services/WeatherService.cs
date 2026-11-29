using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>
/// Погода (TV-67): Open-Meteo без ключа, раз в 30 мин одним одноразовым таймером. Место — из Windows (не чаще раза в сутки,
/// Geolocator не держим подписанным), запасное — координаты из настроек; нет ни того ни другого или нет сети — тихо молчим.
/// Сеть — только api.open-meteo.com, координаты округлены до 0.1°. Последний ответ кэшируется в файл: перезапуск не дёргает сеть.
/// Выключено — ни таймера, ни запросов.
/// </summary>
public sealed class WeatherService : IDisposable
{
    /// <summary>Место из Windows; null — нет разрешения/выключено/не вышло.</summary>
    public delegate Task<GeoPoint?> LocationSource(CancellationToken ct);

    public static readonly string DefaultCachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamicIsland", "weather.json");

    private static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LocationTimeout = TimeSpan.FromSeconds(15);

    private readonly Action<Action> _post;
    private readonly string _cachePath;
    private readonly LocationSource? _location;
    private readonly HttpClient _http;
    private readonly Func<DateTime> _utcNow;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _cts = new();
    private Timer? _timer;
    private readonly bool _useTimer; // тесты зовут RefreshAsync сами
    private bool _on, _disposed;
    private int _busy;

    // Состояние (под _gate)
    private GeoPoint? _windowsPoint, _fallback, _weatherPoint;
    private DateTime? _locTriedUtc;
    private WeatherNow? _weather, _published;
    private bool _everPublished;

    /// <summary>Погода для показа изменилась; null — показывать нечего (нет места, нет сети дольше 3 ч). В UI-потоке.</summary>
    public event Action<WeatherNow?>? Updated;

    public WeatherService(Action<Action> post, string? cachePath = null, LocationSource? location = null,
        HttpMessageHandler? http = null, Func<DateTime>? utcNow = null, bool timer = true)
    {
        _post = post;
        _useTimer = timer;
        _cachePath = cachePath ?? DefaultCachePath;
        _location = location;
        _http = new HttpClient(http ?? CreateHandler(), http == null);
        _http.Timeout = HttpTimeout;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("DynamicIsland");
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>Без редиректов: координаты уходят строго на api.open-meteo.com, а не туда, куда перешлют.</summary>
    internal static SocketsHttpHandler CreateHandler() => new() { AllowAutoRedirect = false };

    /// <summary>Что показывать сейчас (не старше 3 ч); null — ничего.</summary>
    public WeatherNow? Current { get { lock (_gate) return Visible(); } }

    /// <summary>Координаты из настроек — запасной вариант, если Windows место не даёт. null — нет.</summary>
    public void SetFallback(double? lat, double? lon)
    {
        lock (_gate) _fallback = lat is double a && lon is double b ? GeoPoint.Rounded(a, b) : null;
    }

    /// <summary>Включить/выключить из настроек (WeatherEnabled).</summary>
    public void SetEnabled(bool enabled)
    {
        TimeSpan due;
        lock (_gate)
        {
            if (_disposed || enabled == _on) return;
            _on = enabled;
            if (!enabled)
            {
                _timer?.Dispose(); _timer = null;
                PublishIfChanged(force: true, hide: true);
                return;
            }
            LoadCache();
            var age = _weather is WeatherNow w ? _utcNow() - w.FetchedUtc : TimeSpan.MaxValue;
            due = age < WeatherCodes.Refresh ? WeatherCodes.Refresh - age : TimeSpan.Zero;
            PublishIfChanged();
            if (_useTimer) _timer = new Timer(_ => _ = RefreshAsync(), null, due, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Один цикл: место (если пора), запрос, кэш, событие. Ошибки — тихо в журнал.</summary>
    internal async Task RefreshAsync()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var ct = _cts.Token;
            bool askWindows;
            lock (_gate)
            {
                if (!_on || _disposed) return;
                askWindows = _location != null && WeatherCodes.NeedsLocation(_locTriedUtc, _utcNow());
                if (askWindows) _locTriedUtc = _utcNow();
            }
            if (askWindows) await AskWindowsAsync(ct).ConfigureAwait(false);

            GeoPoint? point;
            lock (_gate) point = _windowsPoint ?? _fallback;
            if (point is GeoPoint p)
            {
                var w = await FetchAsync(p, ct).ConfigureAwait(false);
                lock (_gate)
                {
                    if (w != null) { _weather = w; _weatherPoint = p; SaveCache(); }
                    else if (_weatherPoint != p) _weather = null; // место сменилось, а новой погоды нет — старую не показываем
                }
            }
            else lock (_gate) _weather = null;
            lock (_gate) PublishIfChanged();
        }
        catch (Exception ex) { Log.Write($"weather refresh failed: {ex.Message}"); }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
            lock (_gate)
                if (_on && !_disposed) _timer?.Change(WeatherCodes.Refresh, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task AskWindowsAsync(CancellationToken ct)
    {
        try
        {
            using var lcts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lcts.CancelAfter(LocationTimeout);
            var got = await _location!(lcts.Token).ConfigureAwait(false);
            if (got is GeoPoint g)
                lock (_gate) _windowsPoint = GeoPoint.Rounded(g.Lat, g.Lon);
        }
        catch (Exception ex) { Log.Write($"weather location failed: {ex.Message}"); }
    }

    private async Task<WeatherNow?> FetchAsync(GeoPoint p, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync(WeatherCodes.ForecastUri(p), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) { Log.Write($"weather http {(int)resp.StatusCode}"); return null; }
            using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var bytes = await LimitedRead.ReadAsync(s, WeatherCodes.MaxResponseBytes, ct).ConfigureAwait(false);
            if (bytes == null) { Log.Write("weather: response too large"); return null; }
            return WeatherCodes.Parse(System.Text.Encoding.UTF8.GetString(bytes), _utcNow());
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            Log.Write($"weather offline: {ex.GetType().Name}"); // без сети — тихо
            return null;
        }
    }

    private WeatherNow? Visible() =>
        _on && _weather is WeatherNow w && !WeatherCodes.IsStale(w, _utcNow()) ? w : null;

    private void PublishIfChanged(bool force = false, bool hide = false)
    {
        var v = hide ? null : Visible();
        if (!force && _everPublished && Nullable.Equals(v, _published)) return;
        if (!_everPublished && v == null && !force) { _everPublished = true; _published = null; return; } // «ничего» на старте не шлём
        _everPublished = true;
        _published = v;
        _post(() =>
        {
            try { if (!_disposed) Updated?.Invoke(v); }
            catch (Exception ex) { Log.Write($"weather updated failed: {ex.Message}"); }
        });
    }

    // --- Кэш: только округлённые координаты и последний ответ ---

    private sealed record CacheDto(double? WinLat, double? WinLon, DateTime? LocTriedUtc,
        double? Lat, double? Lon, double? TempC, int? Code, bool? IsDay, DateTime? FetchedUtc);

    private void LoadCache()
    {
        try
        {
            if (!File.Exists(_cachePath)) return;
            var c = JsonSerializer.Deserialize<CacheDto>(File.ReadAllText(_cachePath));
            if (c == null) return;
            if (c.WinLat is double wa && c.WinLon is double wo) _windowsPoint = GeoPoint.Rounded(wa, wo);
            _locTriedUtc = c.LocTriedUtc;
            if (c.Lat is double la && c.Lon is double lo && c.TempC is double t && c.Code is int code && c.FetchedUtc is DateTime f)
            {
                _weatherPoint = GeoPoint.Rounded(la, lo);
                _weather = new WeatherNow(t, code, c.IsDay ?? true, DateTime.SpecifyKind(f, DateTimeKind.Utc));
            }
        }
        catch (Exception ex) { Log.Write($"weather cache read failed: {ex.Message}"); }
    }

    private void SaveCache()
    {
        try
        {
            var w = _weather;
            var c = new CacheDto(_windowsPoint?.Lat, _windowsPoint?.Lon, _locTriedUtc,
                _weatherPoint?.Lat, _weatherPoint?.Lon, w?.TempC, w?.Code, w?.IsDay, w?.FetchedUtc);
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            File.WriteAllText(_cachePath, JsonSerializer.Serialize(c));
        }
        catch (Exception ex) { Log.Write($"weather cache write failed: {ex.Message}"); }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _on = false;
            _timer?.Dispose(); _timer = null;
        }
        _cts.Cancel();
        _http.Dispose();
        _cts.Dispose();
    }
}
