using System.Collections.Generic;

namespace DynamicIsland.Core;

/// <summary>TV-64ui: подписи индикатора камеры/микрофона (чистые функции — покрыты тестами).</summary>
public static class CaptureView
{
    /// <summary>Камера — зелёная, микрофон — оранжевый (как привыкли по телефонам).</summary>
    public const string CameraColor = "#30D158";
    public const string MicrophoneColor = "#FF9F0A";

    public static string Color(CaptureDevice d) => d == CaptureDevice.Camera ? CameraColor : MicrophoneColor;

    /// <summary>«Камера: Zoom, Teams»; никто не держит — null (строку прячем).</summary>
    public static string? Line(CaptureDevice d, IReadOnlyList<string> apps)
    {
        if (apps.Count == 0) return null;
        string what = d == CaptureDevice.Camera ? "Камера" : "Микрофон";
        return $"{what}: {string.Join(", ", apps)}";
    }
}
