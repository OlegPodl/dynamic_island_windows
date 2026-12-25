using System;
using System.Windows;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// Кнопка «Копировать код» 2FA: предложение занимает слой уведомления (как HUD), клик по пилюле копирует код.
// На экране — маска и имя приложения, сам код только в буфере (с метками «не запоминать»).
public partial class IslandWindow
{
    private bool _otpActive;
    private OtpService? _otp;

    internal void AttachOtp(OtpService otp)
    {
        _otp = otp;
        otp.Offered += OnOtpOffered;
        otp.Withdrawn += OnOtpWithdrawn;
    }

    private bool _otpPending; // предложение ждёт своей очереди: сначала показывается само уведомление, потом кнопка

    private void OnOtpOffered(OtpOffer offer)
    {
        // Кнопка встаёт сразу; само уведомление (оно ждёт в очереди, пока слой занят) покажется после неё.
        // Раскрыта пилюля — предложение ждёт, пока она свернётся (см. FinishNotification), но не дольше минуты жизни кода.
        _otpPending = true;
        ShowPendingOtp();
    }

    /// <summary>Показывает кнопку, если предложение ещё актуально. true — показали; false — ждёт (раскрыта пилюля) или устарело.</summary>
    private bool ShowPendingOtp()
    {
        if (!_otpPending) return false;
        try
        {
            var offer = _otp?.Current;
            if (offer == null) { _otpPending = false; return false; }
            if (!OtpView.CanShow(Dormant, _state == IslandState.Hover || _hovered)) return false; // ждём
            _otpPending = false;
            ShowHudCore(null, OtpView.Title(offer.AppName), OtpView.OfferBody(offer.Code.Length), OtpView.Glyph, 0, bar: false,
                        duration: OtpView.OfferShown, takeOver: true);
            _otpActive = true;
            return true;
        }
        catch (Exception ex) { Log.Write("otp offer failed: " + ex.GetType().Name); return false; }
    }

    private void OnOtpWithdrawn()
    {
        _otpPending = false;
        // время вышло: если кнопка ещё на экране — убираем; после копирования показ сам завершится по таймеру результата
        if (_otpActive && _state == IslandState.Notification && !_otpCopied) FinishNotification();
    }

    private bool _otpCopied;

    /// <summary>Клик по пилюле, пока показано предложение кода: копируем.</summary>
    private bool TryOtpClick()
    {
        if (!_otpActive || _state != IslandState.Notification || _otp == null || _otpCopied) return false;
        bool ok = false;
        _otpCopied = true; // Copy снимает предложение (Withdrawn) прямо внутри вызова — это не повод закрывать показ
        try { ok = _otp.Copy(_hwnd); }
        catch (Exception ex) { Log.Write("otp copy failed: " + ex.GetType().Name); }
        _otpCopied = ok;
        ShowHudCore(null, ok ? "Код скопирован" : "Код не скопирован", ok ? OtpView.CopiedBody : OtpView.FailedBody, OtpView.Glyph, 0, bar: false,
                    duration: OtpView.ResultShown);
        if (!ok) _otpCopied = false;
        return true;
    }

    private void ResetOtp()
    {
        _otpActive = false;
        _otpCopied = false;
    }
}
