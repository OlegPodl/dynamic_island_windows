using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace DynamicIsland.Core;

/// <summary>
/// Вызов источника, который может бросить (WinRT/COM у чужого приложения): сбой одного вызова не должен выкидывать
/// весь медиа-сеанс. Ошибка → null, остальные поля сеанса читаются дальше. В журнал — одна строка на вызов+приложение
/// за запуск: имя вызова, приложение и тип исключения (без текста трека и без текста ошибки).
/// </summary>
internal static class SafeCall
{
    private static readonly HashSet<string> Seen = new();

    /// <summary>true — про эту пару (вызов, приложение) ещё не писали.</summary>
    internal static bool FirstFailure(string call, string app)
    {
        lock (Seen) return Seen.Add(call + "|" + app);
    }

    internal static string Message(string call, string app, Exception ex) =>
        $"media call failed {call} app={app} {ex.GetType().Name}";

    internal static void ResetForTests() { lock (Seen) Seen.Clear(); }

    private static void Report(string call, string app, Exception ex, Action<string>? log)
    {
        if (log != null && FirstFailure(call, app)) log(Message(call, app, ex));
    }

    internal static T? Try<T>(string call, string app, Func<T?> f, Action<string>? log = null) where T : class
    {
        try { return f(); }
        catch (Exception ex) { Report(call, app, ex, log); return null; }
    }

    internal static async Task<T?> TryAsync<T>(string call, string app, Func<Task<T?>> f, Action<string>? log = null) where T : class
    {
        try { return await f(); }
        catch (Exception ex) { Report(call, app, ex, log); return null; }
    }
}
