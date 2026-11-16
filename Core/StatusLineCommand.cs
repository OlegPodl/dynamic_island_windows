using System;
using System.IO;
using System.Text;

namespace DynamicIsland.Core;

/// <summary>
/// «statusline»: команда строки статуса Claude Code. Читает JSON сессии со stdin, отправляет проценты лимита
/// пилюле и печатает короткую строку. Общий код для DynamicIsland.Hook.exe и DynamicIsland.exe statusline.
/// Никогда не падает и не ждёт: пилюли нет — просто печатает строку.
/// </summary>
internal static class StatusLineCommand
{
    /// <summary>Чистая часть: из текста stdin — строка статуса, и (если есть данные) сообщение для пилюли.</summary>
    public static string Process(string? stdinText, DateTimeOffset now, out string? message)
    {
        var snap = UsageLimits.ParseStatusJson(stdinText, now);
        message = snap == null ? null : UsageLimits.BuildMessage(snap);
        return UsageLimits.FormatLine(snap);
    }

    public static int Run()
    {
        string line = UsageLimits.FormatLine(null);
        try
        {
            var text = ReadStdin();
            line = Process(text, DateTimeOffset.UtcNow, out var message);
            if (message != null) ApiClient.Send(message);
        }
        catch
        {
            // строка статуса не должна ломать Claude Code
        }
        try
        {
            using var stdout = Console.OpenStandardOutput();
            var bytes = new UTF8Encoding(false).GetBytes(line);
            stdout.Write(bytes, 0, bytes.Length);
        }
        catch { }
        return 0;
    }

    /// <summary>stdin как UTF-8, но не больше лимита: больше — считаем мусором и не читаем дальше.</summary>
    private static string? ReadStdin()
    {
        if (!Console.IsInputRedirected) return null;
        using var stdin = Console.OpenStandardInput();
        var buf = new byte[UsageLimits.MaxInputBytes + 1];
        int total = 0, n;
        while (total < buf.Length && (n = stdin.Read(buf, total, buf.Length - total)) > 0) total += n;
        return total > UsageLimits.MaxInputBytes ? null : Encoding.UTF8.GetString(buf, 0, total).TrimStart('﻿');
    }
}
