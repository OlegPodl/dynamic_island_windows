using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Камера или микрофон (TV-64).</summary>
public enum CaptureDevice { Camera, Microphone }

/// <summary>Одна запись ConsentStore: ключ приложения в реестре и метки LastUsedTimeStart/Stop (FILETIME, 0 — нет).</summary>
public readonly record struct CaptureEntry(string Key, bool NonPackaged, long Start, long Stop);

/// <summary>Изменение: приложение App начало (Active) или перестало использовать устройство.</summary>
public readonly record struct CaptureChange(CaptureDevice Device, string App, bool Active);

/// <summary>Чистые правила ConsentStore (TV-64). Покрыто тестами.</summary>
public static class CaptureUse
{
    /// <summary>Устройство занято сейчас: старт записан, а стоп ещё нет (Windows пишет LastUsedTimeStop=0 на время использования).</summary>
    public static bool InUse(long start, long stop) => start != 0 && stop == 0;

    /// <summary>
    /// Имя для показа. NonPackaged: путь с «#» вместо «\» → имя exe без расширения («C:#Zoom#Zoom.exe» → «Zoom»).
    /// Пакет: «Издатель.Имя_хэш» → «Имя» («Microsoft.WindowsCamera_8wekyb3d8bbwe» → «WindowsCamera»).
    /// </summary>
    public static string AppName(string key, bool nonPackaged)
    {
        if (string.IsNullOrWhiteSpace(key)) return "?";
        if (nonPackaged)
        {
            var file = key.Replace('#', '\\');
            int slash = file.LastIndexOf('\\');
            if (slash >= 0) file = file[(slash + 1)..];
            var name = Path.GetFileNameWithoutExtension(file);
            return name.Length > 0 ? name : key;
        }
        int us = key.IndexOf('_');
        var family = us > 0 ? key[..us] : key;
        int dot = family.LastIndexOf('.');
        var shortName = dot >= 0 && dot < family.Length - 1 ? family[(dot + 1)..] : family;
        return shortName.Length > 0 ? shortName : key;
    }
}

/// <summary>
/// Кто сейчас держит камеру/микрофон: сравнивает новый снимок реестра с прошлым и выдаёт только изменения.
/// Не потокобезопасен — вызывающий держит lock.
/// </summary>
public sealed class CaptureTracker
{
    private readonly Dictionary<CaptureDevice, Dictionary<string, string>> _active = new()
    {
        [CaptureDevice.Camera] = new(StringComparer.OrdinalIgnoreCase),
        [CaptureDevice.Microphone] = new(StringComparer.OrdinalIgnoreCase),
    };

    /// <summary>Принять полный снимок устройства; вернуть изменения (сначала выключения, потом включения).</summary>
    public IReadOnlyList<CaptureChange> Update(CaptureDevice device, IEnumerable<CaptureEntry> snapshot)
    {
        var now = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in snapshot)
            if (CaptureUse.InUse(e.Start, e.Stop)) now[e.Key] = CaptureUse.AppName(e.Key, e.NonPackaged);

        var was = _active[device];
        var changes = new List<CaptureChange>();
        foreach (var (key, app) in was)
            if (!now.ContainsKey(key)) changes.Add(new CaptureChange(device, app, false));
        foreach (var (key, app) in now)
            if (!was.ContainsKey(key)) changes.Add(new CaptureChange(device, app, true));
        _active[device] = now;
        return changes;
    }

    /// <summary>Устройство занято хоть кем-то.</summary>
    public bool IsActive(CaptureDevice device) => _active[device].Count > 0;

    /// <summary>Кто держит устройство сейчас (имена для показа, по алфавиту, без повторов).</summary>
    public IReadOnlyList<string> Apps(CaptureDevice device) =>
        _active[device].Values.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
}
