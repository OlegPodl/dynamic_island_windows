using System;
using System.Windows;
using System.Windows.Controls;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// кто держит камеру/микрофон. Точки в свёрнутой пилюле (зелёная — камера, оранжевая — микрофон),
// имена приложений — в хабе под часами. Обновляемся только по событию сервиса (оно уже в UI-потоке), без таймеров.
// Имена приложений в журнал не пишем.
public partial class IslandWindow
{
    private CaptureIndicatorService? _capture;

    internal void AttachCapture(CaptureIndicatorService capture)
    {
        _capture = capture;
        capture.Changed += OnCaptureChanged;
        UpdateCapture();
    }

    private void DetachCapture()
    {
        if (_capture != null) _capture.Changed -= OnCaptureChanged;
        _capture = null;
    }

    private void OnCaptureChanged(CaptureChange _)
    {
        try { UpdateCapture(); }
        catch (Exception ex) { Log.Write($"capture ui failed: {ex.GetType().Name}"); }
    }

    private void UpdateCapture()
    {
        var c = _capture;
        bool cam = c?.IsActive(CaptureDevice.Camera) == true;
        bool mic = c?.IsActive(CaptureDevice.Microphone) == true;

        var camV = cam ? Visibility.Visible : Visibility.Collapsed;
        var micV = mic ? Visibility.Visible : Visibility.Collapsed;
        CaptureCamDot.Visibility = camV;
        CaptureMicDot.Visibility = micV;
        CaptureCamDotMedia.Visibility = camV;
        CaptureMicDotMedia.Visibility = micV;

        SetCaptureLine(HubCaptureCam, cam && c != null ? CaptureView.Line(CaptureDevice.Camera, c.Apps(CaptureDevice.Camera)) : null);
        SetCaptureLine(HubCaptureMic, mic && c != null ? CaptureView.Line(CaptureDevice.Microphone, c.Apps(CaptureDevice.Microphone)) : null);
        HubGreeting.Visibility = Greeting.Visible(HubCaptureCam.Visibility == Visibility.Visible, HubCaptureMic.Visibility == Visibility.Visible)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void SetCaptureLine(TextBlock line, string? text)
    {
        line.Text = text ?? "";
        line.ToolTip = text;
        line.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
    }
}
