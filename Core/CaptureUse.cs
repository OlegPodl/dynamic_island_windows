using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Камера или микрофон (TV-64).</summary>
public enum CaptureDevice { Camera, Microphone }

/// <summary>Изменение: приложение App начало (Active) или перестало использовать устройство.</summary>
public readonly record struct CaptureChange(CaptureDevice Device, string App, bool Active);

/// <summary>Чистые правила индикатора (TV-64). Покрыто тестами.</summary>
public static class CaptureUse
{
    /// <summary>Имя для показа из пути exe: «C:\Program Files\Zoom\bin\Zoom.exe» → «Zoom». Пусто — null.</summary>
    public static string? AppName(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return null;
        var name = Path.GetFileNameWithoutExtension(exePath.TrimEnd('\\', '/'));
        return name.Length > 0 ? name : null;
    }

    /// <summary>
    /// Имя для показа: описание файла («Telegram Desktop», ≤40 симв.), иначе имя exe. exe на сетевом пути (UNC/сетевой диск) —
    /// только имя exe: описание не читаем, чтобы не ходить в сеть.
    /// </summary>
    public static string? DisplayName(string? exePath, Func<string, DriveType> driveType, Func<string, string?> description)
    {
        var exe = AppName(exePath);
        if (exe == null) return null;
        if (FileShelf.IsNetworkPath(exePath!, driveType)) return exe;
        string? desc = null;
        try { desc = description(exePath!)?.Trim(); } catch { }
        return !string.IsNullOrEmpty(desc) && desc.Length <= 40 ? desc : exe;
    }
}

/// <summary>
/// Кто сейчас держит камеру/микрофон: сравнивает новый снимок (имена приложений) с прошлым и выдаёт только изменения.
/// Несколько процессов одного приложения — одно имя. Не потокобезопасен — вызывающий держит lock.
/// </summary>
public sealed class CaptureTracker
{
    private readonly Dictionary<CaptureDevice, HashSet<string>> _active = new()
    {
        [CaptureDevice.Camera] = new(StringComparer.OrdinalIgnoreCase),
        [CaptureDevice.Microphone] = new(StringComparer.OrdinalIgnoreCase),
    };

    /// <summary>Принять полный снимок устройства; вернуть изменения (сначала выключения, потом включения).</summary>
    public IReadOnlyList<CaptureChange> Update(CaptureDevice device, IEnumerable<string> apps)
    {
        var now = new HashSet<string>(apps.Where(a => !string.IsNullOrWhiteSpace(a)), StringComparer.OrdinalIgnoreCase);
        var was = _active[device];
        var changes = new List<CaptureChange>();
        foreach (var app in was.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
            if (!now.Contains(app)) changes.Add(new CaptureChange(device, app, false));
        var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in now.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
        {
            if (was.TryGetValue(app, out var same)) next.Add(same); // имя как было: «выкл» придёт с тем же текстом, что «вкл»
            else { next.Add(app); changes.Add(new CaptureChange(device, app, true)); }
        }
        _active[device] = next;
        return changes;
    }

    /// <summary>Устройство занято хоть кем-то.</summary>
    public bool IsActive(CaptureDevice device) => _active[device].Count > 0;

    /// <summary>Кто держит устройство сейчас (имена для показа, по алфавиту).</summary>
    public IReadOnlyList<string> Apps(CaptureDevice device) =>
        _active[device].OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
}
