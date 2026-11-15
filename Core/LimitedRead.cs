using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DynamicIsland.Core;

/// <summary>Чтение потока целиком, но не больше лимита (обложки треков и т.п. приходят от чужих приложений).</summary>
internal static class LimitedRead
{
    /// <summary>Все байты потока; null — данных больше maxBytes (дальше не читаем).</summary>
    public static async Task<byte[]?> ReadAsync(Stream stream, int maxBytes, CancellationToken ct = default)
    {
        var buffer = new byte[Math.Min(maxBytes + 1, 81920)];
        using var ms = new MemoryStream();
        while (true)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (n == 0) break;
            if (ms.Length + n > maxBytes) return null;
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }
}
