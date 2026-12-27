using System;
using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>Одна запись списка «Уведомления» в хабе. Тексты уже очищены, код подтверждения замаскирован.</summary>
public sealed record NotificationRecord(string AppName, string Title, string Body, DateTime AtUtc, uint? Id = null, string? AppId = null)
{
    /// <summary>Второй тап открывает приложение только если известен и номер уведомления, и приложение.</summary>
    public bool CanOpen => Id != null && !string.IsNullOrEmpty(AppId);
}

/// <summary>
/// Последние уведомления для хаба. Только память процесса: на диск и в журнал не пишется, при выходе исчезает.
/// Кольцо ограничено по числу и длине текстов; если в уведомлении есть код подтверждения (OtpCode.Find),
/// все цифры в заголовке и тексте заменяются точками — код остаётся только в кнопке «Копировать» с её 60 секундами.
/// </summary>
public sealed class NotificationHistory
{
    public const int Capacity = 20, MaxTitle = 120, MaxBody = 300;
    public const char MaskChar = '\u2022';

    private readonly object _lock = new();
    private readonly LinkedList<NotificationRecord> _items = new();
    private readonly Func<DateTime> _now;

    public NotificationHistory(Func<DateTime>? now = null) => _now = now ?? (() => DateTime.UtcNow);

    /// <summary>Вызывается с любого потока, чужие строки очищаются здесь.</summary>
    public event Action? Changed;

    public void Add(string? appName, string? title, string? body, uint? id = null, string? appId = null)
    {
        var t = SafeText.Clean(title, MaxTitle);
        var b = SafeText.Clean(body, MaxBody);
        if (t.Length == 0 && b.Length == 0) return;
        if (OtpCode.Find(t, b) != null) { t = MaskDigits(t); b = MaskDigits(b); }
        var rec = new NotificationRecord(SafeText.Clean(appName, SafeText.MaxAppName), t, b, _now(), id, SafeText.Clean(appId, SafeText.MaxAppId));
        lock (_lock)
        {
            _items.AddFirst(rec);
            while (_items.Count > Capacity) _items.RemoveLast();
        }
        Changed?.Invoke();
    }

    /// <summary>Новые сверху.</summary>
    public IReadOnlyList<NotificationRecord> Snapshot()
    {
        lock (_lock) return _items.ToList();
    }

    /// <summary>
    /// Убирает записи, которых уже нет в центре уведомлений Windows (прочитали в самом приложении, смахнули).
    /// Записи без Id и записи новее <paramref name="sinceUtc"/> (пришли во время сверки) не трогает.
    /// </summary>
    public void Retain(ISet<uint> currentIds, DateTime sinceUtc)
    {
        bool changed = false;
        lock (_lock)
        {
            var node = _items.First;
            while (node != null)
            {
                var next = node.Next;
                var r = node.Value;
                if (r.Id is uint id && r.AtUtc < sinceUtc && !currentIds.Contains(id)) { _items.Remove(node); changed = true; }
                node = next;
            }
        }
        if (changed) Changed?.Invoke();
    }

    public int Count { get { lock (_lock) return _items.Count; } }

    public void Clear()
    {
        lock (_lock) _items.Clear();
        Changed?.Invoke();
    }

    public static string MaskDigits(string s) => string.Create(s.Length, s, (span, src) =>
    {
        for (int i = 0; i < src.Length; i++) span[i] = char.IsDigit(src[i]) ? MaskChar : src[i];
    });

    /// <summary>«сейчас», «5 мин», «2 ч», «вчера».</summary>
    public static string Age(DateTime atUtc, DateTime nowUtc)
    {
        var d = nowUtc - atUtc;
        if (d < TimeSpan.FromMinutes(1)) return "сейчас";
        if (d < TimeSpan.FromHours(1)) return (int)d.TotalMinutes + " мин";
        if (d < TimeSpan.FromDays(1)) return (int)d.TotalHours + " ч";
        return "вчера";
    }
}
