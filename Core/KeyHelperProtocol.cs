using System;

namespace DynamicIsland.Core;

/// <summary>
/// Договор между пилюлей (обычные права) и помощником перехвата Win/Alt+Tab (повышенные права, TV-148). Общий для обоих процессов.
/// Помощник ничего не принимает от пилюли: по каналу в сторону пилюли идут одиночные байты — номера <see cref="InterceptAction"/> (ни кодов клавиш,
/// ни текста). Единственное, что помощник «слышит» снизу, — само подключение клиента к каналу («перехват нужен») и его отключение; байты, пришедшие
/// от клиента, читаются только чтобы заметить обрыв и отбрасываются, не разбираются.
/// </summary>
public static class KeyHelperProtocol
{
    public const string HelperExeName = "DynamicIsland.KeyHelper.exe";
    private const string PipePrefix = "DynamicIsland.KeyHelper.";

    /// <summary>Имя канала для пользователя (SID вида S-1-5-21-…): у разных пользователей на одной машине каналы разные.</summary>
    public static string PipeName(string? userSid)
    {
        var sid = userSid ?? "";
        foreach (var c in sid) if (!(char.IsAsciiLetterOrDigit(c) || c == '-')) return "";
        return sid.Length == 0 || sid.Length > 80 ? "" : PipePrefix + sid;
    }

    /// <summary>SDDL канала: этот пользователь только ЧИТАЕТ (писать в канал помощника он не может вовсе), плюс система; чужим пользователям и сети — нет.</summary>
    public static string PipeSddl(string userSid) => $"D:(A;;GR;;;{userSid})(A;;GA;;;SY)";

    /// <summary>Байт события → действие. Нулевое и неизвестные значения отбрасываются.</summary>
    public static bool TryDecode(int b, out InterceptAction action)
    {
        action = InterceptAction.None;
        if (b < (int)InterceptAction.OpenStart || b > (int)InterceptAction.SwitcherCancel) return false;
        action = (InterceptAction)b;
        return true;
    }

    public static byte Encode(InterceptAction a) => (byte)a;

    /// <summary>Нужно ли что-то отправлять пилюле (None не шлём).</summary>
    public static bool ShouldSend(InterceptAction a) => a != InterceptAction.None;
}

/// <summary>Что делать хуку с ответом автомата: общее решение для пилюли и помощника (одно место, одни тесты).</summary>
public readonly record struct InterceptDecision(bool ResetAndPass, bool InjectMask, InterceptAction Action, bool Swallow)
{
    public static InterceptDecision Decide(InterceptResult r, bool fullscreenAtDown, bool higherAtDown)
    {
        // полноэкранное (игра) или окно с правами выше наших спереди: пусть работают обычные Win и Alt+Tab; решение — по состоянию на нажатии Win/Alt
        if (r.Action is InterceptAction.OpenStart or InterceptAction.OpenSwitcher && !KeyInterceptPolicy.AllowAction(r.Action, fullscreenAtDown, higherAtDown))
            return new InterceptDecision(true, false, InterceptAction.None, false);
        return new InterceptDecision(false, r.InjectMask, r.Action, r.Swallow);
    }
}
