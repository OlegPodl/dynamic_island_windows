using System;
using System.Threading;
using System.Windows.Input;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using DynamicIsland.Services;

namespace DynamicIsland.UI;

// TV-85: плитка «Текст» в хабе и горячая клавиша. Открывается рамка выделения; распознанный текст — обычной записью в буфер
// (решение владельца: виден в истории пилюли и в Win+V), в пилюле только короткое подтверждение. В журнал текст не пишется.
public partial class IslandWindow
{
    private ScreenTextOverlay? _textOverlay;
    private CancellationTokenSource? _textRecognition; // не null — распознавание ещё идёт

    private void HubScreenText_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // клик не должен дойти до самой пилюли
        StartScreenText();
    }

    /// <summary>Из плитки хаба и по горячей клавише. Раскрытую пилюлю сворачиваем, уведомление не перебиваем.</summary>
    internal void StartScreenText()
    {
        if (_textOverlay != null || _textRecognition != null) return;
        try
        {
            if (_state == IslandState.Hover) GoCompact();
            _textOverlay = new ScreenTextOverlay(OnTextArea);
            _textOverlay.Show();
            _textOverlay.Activate(); // фокус — для Esc
        }
        catch (Exception ex)
        {
            _textOverlay = null;
            Log.Write($"screentext open failed: {ex.GetType().Name}");
        }
    }

    private async void OnTextArea((int X, int Y, int Width, int Height)? area)
    {
        _textOverlay = null;
        if (area is not { } a) return;
        var cts = _textRecognition = new CancellationTokenSource();
        try
        {
            var result = await ScreenTextService.RecognizeAsync(a.X, a.Y, a.Width, a.Height, cts.Token);
            if (cts.IsCancellationRequested) return;
            bool copied = result.Status == ScreenTextStatus.Ok && ClipboardNative.WriteText(_hwnd, result.Text);
            ShowTextToast(result.Status, copied);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Write($"screentext failed: {ex.GetType().Name}"); // только тип: в сообщении может оказаться содержимое
            if (!cts.IsCancellationRequested) ShowTextToast(ScreenTextStatus.Failed, false);
        }
        finally
        {
            _textRecognition = null;
            cts.Dispose();
        }
    }

    private void ShowTextToast(ScreenTextStatus status, bool copied)
    {
        var (title, body) = ScreenTextView.Toast(status, copied);
        _queue.Enqueue(new IslandItem
        {
            AppName = "Текст с экрана",
            Title = title,
            Body = body,
            Glyph = ScreenTextGlyph,
            Duration = TimeSpan.FromSeconds(2.5),
        });
    }

    internal const string ScreenTextGlyph = ""; // Font (Segoe Fluent Icons)

    private void CloseScreenText()
    {
        _textRecognition?.Cancel();
        var o = _textOverlay;
        _textOverlay = null;
        o?.Close();
    }
}
