using System;
using System.Windows.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>
/// Коды подтверждения из уведомлений. Интерфейс для экрана:
///  • <see cref="Offered"/> — пришёл код; <see cref="Current"/> — актуальное предложение (null, если его нет или оно старше минуты);
///  • <see cref="Copy"/> — по кнопке кладёт код в буфер с метками «не запоминать» и через 30 с стирает, если буфер не менялся;
///  • <see cref="Withdrawn"/> — предложение снято (время вышло или код скопирован) — кнопку убрать.
/// Код живёт только в памяти, в журнал не пишется (OtpOffer.ToString его скрывает), на диск не попадает.
/// </summary>
public sealed class OtpService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Func<bool> _isEnabled;
    private readonly Func<DateTime> _now;
    private OtpOffer? _current;
    private DispatcherTimer? _expire, _clear;
    private string? _copied;
    private IntPtr _clearHwnd;

    public OtpService(Dispatcher dispatcher, Func<bool> isEnabled, Func<DateTime>? now = null)
    {
        _dispatcher = dispatcher;
        _isEnabled = isEnabled;
        _now = now ?? (() => DateTime.UtcNow);
    }

    public event Action<OtpOffer>? Offered;
    public event Action? Withdrawn;

    /// <summary>Актуальное предложение или null.</summary>
    public OtpOffer? Current
    {
        get
        {
            var c = _current;
            return c != null && _now() - c.ShownUtc < OtpCode.OfferLifetime ? c : null;
        }
    }

    /// <summary>Вызывается NotificationService для каждого показанного уведомления (поток не важен).</summary>
    public void Consider(string appName, string? title, string? body)
    {
        if (!_isEnabled()) return;
        var code = OtpCode.Find(title, body);
        if (code == null) return;
        var offer = new OtpOffer(code, SafeText.Clean(appName, SafeText.MaxAppName), _now());
        Log.Write("otp: code offered " + offer); // длина и приложение, не сам код
        _dispatcher.BeginInvoke(new Action(() => Set(offer)));
    }

    private void Set(OtpOffer offer)
    {
        _current = offer;
        _expire?.Stop();
        _expire = new DispatcherTimer(OtpCode.OfferLifetime, DispatcherPriority.Background, (_, _) => Drop(), _dispatcher);
        Offered?.Invoke(offer);
    }

    private void Drop()
    {
        _expire?.Stop();
        if (_current == null) return;
        _current = null;
        Withdrawn?.Invoke();
    }

    /// <summary>Копирует текущий код. hwnd — окно пилюли (владелец буфера). false — предложения нет или буфер занят.</summary>
    public bool Copy(IntPtr hwnd)
    {
        var offer = Current;
        if (offer == null) return false;
        if (!ClipboardNative.WriteSecretText(hwnd, offer.Code)) return false;
        _copied = offer.Code;
        _clearHwnd = hwnd;
        _clear?.Stop();
        _clear = new DispatcherTimer(OtpCode.ClipboardLifetime, DispatcherPriority.Background, (_, _) => ClearClipboard(), _dispatcher);
        Drop();
        return true;
    }

    private void ClearClipboard()
    {
        _clear?.Stop();
        var code = _copied;
        _copied = null;
        if (code != null) ClipboardNative.ClearIfText(_clearHwnd, code);
    }

    public void Dispose()
    {
        _expire?.Stop();
        _clear?.Stop();
        if (_copied != null) ClearClipboard(); // выходим раньше срока — код в буфере не оставляем
        _current = null;
    }
}
