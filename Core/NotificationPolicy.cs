using System;
using System.Collections.Generic;

namespace DynamicIsland.Core;

/// <summary>Приложение, чьё уведомление уже приходило: нужно только для списка переключателей в настройках — id и имя, без содержимого.</summary>
public sealed class KnownNotificationApp
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>Какие уведомления не показывать (по приложению) и как долго склеивать повторы. Чистые правила — покрыты тестами.</summary>
public static class NotificationPolicy
{
    /// <summary>Сколько приложений помним для списка в настройках; при переполнении уходит самое старое.</summary>
    public const int MaxKnownApps = 50;

    public const int DefaultMergeSeconds = 10, MaxMergeSeconds = 120;
    public const int DefaultChatCooldownSeconds = 45, MaxChatCooldownSeconds = 300;

    /// <summary>Пауза «тихого чата» из настройки: 0 и меньше — выключено, иначе не больше MaxChatCooldownSeconds.</summary>
    public static TimeSpan ChatCooldown(int seconds) => TimeSpan.FromSeconds(Math.Clamp(seconds, 0, MaxChatCooldownSeconds));

    /// <summary>Приложение отключено пользователем. Регистр id не важен; нет id или списка — не отключено.</summary>
    public static bool IsMuted(string? appId, IReadOnlyCollection<string>? muted)
    {
        if (string.IsNullOrWhiteSpace(appId) || muted == null || muted.Count == 0) return false;
        var id = SafeText.Clean(appId, SafeText.MaxAppId); // тот же вид, что сохраняется в списке известных
        foreach (var m in muted)
            if (string.Equals(m, id, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Окно склейки из настройки: 0 и меньше — выключено, иначе не больше MaxMergeSeconds.</summary>
    public static TimeSpan MergeWindow(int seconds) => TimeSpan.FromSeconds(Math.Clamp(seconds, 0, MaxMergeSeconds));

    /// <summary>Строка журнала о показанном уведомлении: имя и id приложения — чужие строки, только очищенные и обрезанные.</summary>
    public static string SeenLine(uint id, string? appName, string? appId) =>
        $"notif {id}: '{SafeText.Clean(appName, SafeText.MaxAppName)}' ({SafeText.Clean(appId, SafeText.MaxAppId)})";

    /// <summary>
    /// Запомнить приложение для списка настроек. true — список изменился (его надо сохранить).
    /// Новое приложение уходит в конец, при переполнении выбрасывается самое старое (первое).
    /// </summary>
    public static bool Remember(List<KnownNotificationApp> list, string? id, string? name)
    {
        id = SafeText.Clean(id, SafeText.MaxAppId);
        if (id.Length == 0) return false;
        var cleanName = SafeText.Clean(name, SafeText.MaxAppName);
        var shown = cleanName.Length == 0 ? id : cleanName;
        var exist = list.Find(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
        if (exist != null)
        {
            if (exist.Name == shown) return false;
            exist.Name = shown;
            return true;
        }
        list.Add(new KnownNotificationApp { Id = id!, Name = shown });
        while (list.Count > MaxKnownApps) list.RemoveAt(0);
        return true;
    }
}
