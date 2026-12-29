using System;
using System.Threading.Tasks;

namespace DynamicIsland.Core;

/// <summary>
/// Вызов источника, который может бросить (WinRT/COM у чужого приложения): сбой одного вызова не должен выкидывать
/// весь медиа-сеанс. Ошибка → null, остальные поля сеанса читаются дальше.
/// </summary>
internal static class SafeCall
{
    internal static T? Try<T>(Func<T?> f) where T : class
    {
        try { return f(); }
        catch { return null; }
    }

    internal static async Task<T?> TryAsync<T>(Func<Task<T?>> f) where T : class
    {
        try { return await f(); }
        catch { return null; }
    }
}
