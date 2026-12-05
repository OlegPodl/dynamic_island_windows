using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace DynamicIsland.Services;

/// <summary>
/// Текст с экрана (TV-85), ядро: снять прямоугольник и распознать офлайн (Windows.Media.Ocr). Оверлей выделения — frontend.
/// Без фоновой работы: движок и кадр живут только на время вызова. Буфер обмена не трогает — его кладёт вызывающий.
/// Распознанный текст и кадр не пишутся ни в журнал, ни на диск.
/// </summary>
public static class ScreenTextService
{
    /// <summary>
    /// Прямоугольник в физических пикселях виртуального экрана (левее/выше основного монитора — отрицательные).
    /// Оверлей выделения должен быть уже закрыт. Работа идёт не в UI-потоке; кроме отмены, исключений нет.
    /// </summary>
    public static Task<ScreenTextResult> RecognizeAsync(int x, int y, int width, int height, CancellationToken ct = default) =>
        RecognizeAsync(new Rectangle(x, y, width, height), CaptureScreen, ct);

    internal static Task<ScreenTextResult> RecognizeAsync(Rectangle area, Func<Rectangle, Bitmap> capture, CancellationToken ct = default) =>
        Task.Run(async () =>
        {
            if (!ScreenTextRules.IsValidSize(area.Width, area.Height, (int)OcrEngine.MaxImageDimension)) return ScreenTextResult.Of(ScreenTextStatus.Failed);
            try
            {
                return await ReadAsync(area, capture, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Write($"screen text failed: {ex.GetType().Name}"); // только тип: в сообщении может оказаться содержимое
                return ScreenTextResult.Of(ScreenTextStatus.Failed);
            }
            finally { ReleaseMemory(); } // после выхода из ReadAsync: движок, кадр и результат уже никто не держит
        }, ct);

    private static async Task<ScreenTextResult> ReadAsync(Rectangle area, Func<Rectangle, Bitmap> capture, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var engine = CreateEngine(); // лениво: движок живёт только на время вызова
        if (engine == null) return ScreenTextResult.Of(ScreenTextStatus.NoLanguage);
        using var shot = capture(area);
        int scale = ScreenTextRules.Scale(shot.Width, shot.Height, (int)OcrEngine.MaxImageDimension);
        using var frame = ToSoftware(shot, scale);
        var read = await engine.RecognizeAsync(frame).AsTask(ct).ConfigureAwait(false);
        var lines = read.Lines.Select(l => (IReadOnlyList<OcrToken>)Tokens(l)).ToList();
        // Второй проход — только когда есть что перепроверять: не больше одного лишнего распознавания того же кадра
        if (!IsRussian(engine) || !ScreenTextRules.NeedsLatinPass(lines) || CreateLatinEngine() is not { } latin)
            return ScreenTextRules.FromLines(read.Lines.Select(l => l.Text));
        var english = await latin.RecognizeAsync(frame).AsTask(ct).ConfigureAwait(false);
        return ScreenTextRules.FromLines(ScreenTextRules.MergeLatin(lines, english.Lines.SelectMany(Tokens).ToList()));
    }

    private static List<OcrToken> Tokens(OcrLine line) =>
        line.Words.Select(w => new OcrToken(w.Text, w.BoundingRect.X, w.BoundingRect.Y, w.BoundingRect.Width, w.BoundingRect.Height)).ToList();

    private static bool IsRussian(OcrEngine engine) => engine.RecognizerLanguage.LanguageTag.StartsWith("ru", StringComparison.OrdinalIgnoreCase);

    private static OcrEngine? CreateLatinEngine()
    {
        var tag = OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag)
            .FirstOrDefault(t => t.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        return tag == null ? null : OcrEngine.TryCreateFromLanguage(new Language(tag));
    }

    /// <summary>
    /// Возвращаем память распознавания системе: объекты WinRT отпускаются только финализаторами, буферы кадра — сборкой.
    /// Владельцу важна лёгкая пилюля, а вызов редкий и по нажатию.
    /// </summary>
    private static void ReleaseMemory()
    {
        Interlocked.Increment(ref _releases);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
    }

    /// <summary>Для тестов: сколько раз возвращали память.</summary>
    internal static int Releases => Volatile.Read(ref _releases);
    private static int _releases;

    private static OcrEngine? CreateEngine()
    {
        var installed = OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToArray();
        var tag = ScreenTextRules.PickLanguage(installed, OcrEngine.TryCreateFromUserProfileLanguages()?.RecognizerLanguage.LanguageTag);
        return tag == null ? null : OcrEngine.TryCreateFromLanguage(new Language(tag));
    }

    private static Bitmap CaptureScreen(Rectangle area)
    {
        var shot = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var g = Graphics.FromImage(shot);
            g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            return shot;
        }
        catch { shot.Dispose(); throw; }
    }

    private static SoftwareBitmap ToSoftware(Bitmap source, int scale)
    {
        var scaled = Scaled(source, scale);
        try { return Copy(scaled); }
        finally { if (!ReferenceEquals(scaled, source)) scaled.Dispose(); }
    }

    /// <summary>Без увеличения — тот же кадр, без лишней копии в памяти.</summary>
    internal static Bitmap Scaled(Bitmap source, int scale)
    {
        if (scale == 1) return source;
        var scaled = new Bitmap(source.Width * scale, source.Height * scale, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(scaled);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(source, new Rectangle(0, 0, scaled.Width, scaled.Height));
        return scaled;
    }

    private static SoftwareBitmap Copy(Bitmap scaled)
    {
        var data = scaled.LockBits(new Rectangle(0, 0, scaled.Width, scaled.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var bytes = new byte[scaled.Width * scaled.Height * 4];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            return SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8, scaled.Width, scaled.Height, BitmapAlphaMode.Premultiplied);
        }
        finally { scaled.UnlockBits(data); }
    }
}
