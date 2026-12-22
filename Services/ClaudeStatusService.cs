using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows.Threading;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>Порядок важен: при нескольких сессиях показывается самое «срочное» состояние.</summary>
public enum ClaudeState { None = 0, Done = 1, Working = 2, Waiting = 3 }

/// <summary>
/// Состояние Claude Code по его хукам. Сессий может быть несколько (несколько терминалов) —
/// показываем самое срочное: ждёт вас > работает > закончил.
/// Все методы вызываются в UI-потоке.
/// </summary>
public sealed class ClaudeStatusService
{
    private static readonly TimeSpan WorkingTimeout = TimeSpan.FromMinutes(20); // Claude упал или закрыли терминал
    private static readonly TimeSpan WaitingTimeout = TimeSpan.FromHours(3);
    private static readonly TimeSpan DoneTimeout = TimeSpan.FromMinutes(15); // белый кружок — просто напоминание

    private readonly Dictionary<string, Session> _sessions = new();

    /// <summary>Hwnd — окно консоли, Pids — цепочка родительских процессов хука (ближайший первым).</summary>
    private sealed record Session(ClaudeState State, DateTime At, long Hwnd, int[] Pids, int OwnerPid);
    private readonly DispatcherTimer _expiryTimer;

    public ClaudeState State { get; private set; }

    public event Action<ClaudeState>? Changed;

    public ClaudeStatusService()
    {
        _expiryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _expiryTimer.Tick += (_, _) => Expire();
    }

    public void HandleHook(JsonElement ev, long hwnd = 0, int[]? pids = null)
    {
        if (ev.ValueKind != JsonValueKind.Object)
        {
            Log.Write(BadEventLine(ev));
            return;
        }
        var name = GetString(ev, "hook_event_name") ?? "";
        var session = LimitSessionId(GetString(ev, "session_id"));

        ClaudeState? state = name switch
        {
            "UserPromptSubmit" or "PreToolUse" or "PostToolUse" or "SubagentStop" or "PreCompact" => ClaudeState.Working,
            "PermissionRequest" => ClaudeState.Waiting,
            "Notification" => ClassifyNotification(ev),
            "Stop" => ClaudeState.Done,
            _ => null,
        };

        Log.Write($"claude {SafeText.Clean(session, 8)}: {SafeText.Clean(name, MaxLoggedType)} -> {(name == "SessionEnd" ? "end" : state?.ToString() ?? "-")}" +
                  (hwnd != 0 || pids is { Length: > 0 } ? $" (hwnd {hwnd:X}, pids {string.Join(",", pids ?? Array.Empty<int>())})" : ""));

        if (name == "SessionEnd")
            _sessions.Remove(session);
        else if (state != null)
        {
            // Окно запоминаем из последнего события, где оно было
            _sessions.TryGetValue(session, out var old);
            if (old == null) EvictOldest();
            var chain = pids is { Length: > 0 } ? pids : old?.Pids ?? Array.Empty<int>();
            _sessions[session] = new Session(state.Value, DateTime.UtcNow,
                hwnd != 0 ? hwnd : old?.Hwnd ?? 0,
                chain,
                old is { OwnerPid: > 0 } ? old.OwnerPid : FindClaudeProcess(chain));
        }
        else
            return;

        Recompute();
    }

    /// <summary>permission_prompt — ждёт разрешения; idle_prompt — закончил и ждёт следующего сообщения.</summary>
    /// <summary>Синий кружок — только когда Claude действительно ждёт ответа; прочие уведомления состояние не меняют.</summary>
    private static ClaudeState? ClassifyNotification(JsonElement ev)
    {
        var type = GetString(ev, "notification_type") ?? "";
        var message = (GetString(ev, "message") ?? "").ToLowerInvariant();
        Log.Write(NotificationLine(type, message));

        if (type == "idle_prompt") return ClaudeState.Done;
        if (type == "permission_prompt" || type == "elicitation_dialog") return ClaudeState.Waiting;
        if (type.Length > 0) return null;

        // Старые версии Claude Code не присылают notification_type
        if (message.Contains("waiting for your input")) return ClaudeState.Done;
        if (message.Contains("permission") || message.Contains("needs your")) return ClaudeState.Waiting;
        return null;
    }

    private const int MaxLoggedType = 64;

    /// <summary>Сессий не больше стольки (хук из чужого процесса не должен растить словарь без предела, TV-110).</summary>
    internal const int MaxSessions = 64;
    internal const int MaxSessionIdLength = 128;

    internal static string LimitSessionId(string? id) =>
        string.IsNullOrEmpty(id) ? "default" : id.Length > MaxSessionIdLength ? id[..MaxSessionIdLength] : id;

    internal int SessionCount => _sessions.Count;

    /// <summary>Перед добавлением новой сессии: при переполнении уходит самая давняя по времени события.</summary>
    private void EvictOldest()
    {
        while (_sessions.Count >= MaxSessions)
        {
            var oldest = _sessions.MinBy(kv => kv.Value.At).Key;
            _sessions.Remove(oldest);
        }
    }

    // Журнал лежит на диске: текст сообщения и сырое событие туда не пишутся — только тип и длина

    internal static string BadEventLine(JsonElement ev) => $"claude: bad event ({ev.ValueKind}), length {ev.ToString().Length}";

    internal static string NotificationLine(string type, string message) =>
        $"claude notification: type='{SafeText.Clean(type, MaxLoggedType)}' length {message.Length}";

    /// <summary>Процесс самого Claude Code среди родителей хука: по нему видно, что сессию закрыли без SessionEnd.</summary>
    private static int FindClaudeProcess(int[] chain)
    {
        foreach (var pid in chain)
        {
            try
            {
                using var p = System.Diagnostics.Process.GetProcessById(pid);
                var name = p.ProcessName;
                if (name.Equals("claude", StringComparison.OrdinalIgnoreCase) || name.Equals("node", StringComparison.OrdinalIgnoreCase))
                    return pid;
            }
            catch
            {
                // процесс уже завершился (например, промежуточная оболочка)
            }
        }
        return 0;
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private void Expire()
    {
        var now = DateTime.UtcNow;
        var stale = _sessions.Where(kv => now - kv.Value.At > TimeoutFor(kv.Value.State)
                                          || (kv.Value.OwnerPid > 0 && !IsAlive(kv.Value.OwnerPid)))
            .Select(kv => kv.Key).ToList();
        if (stale.Count == 0) return;
        foreach (var key in stale) _sessions.Remove(key);
        Recompute();
    }

    /// <summary>Убирает завершённые сессии: пользователь уже посмотрел (кликнул по кружку).</summary>
    public void DismissDone()
    {
        var done = _sessions.Where(kv => kv.Value.State == ClaudeState.Done).Select(kv => kv.Key).ToList();
        if (done.Count == 0) return;
        foreach (var key in done) _sessions.Remove(key);
        Recompute();
    }

    /// <summary>Окно самой срочной сессии (при равенстве — последней активной).</summary>
    public (long Hwnd, int[] Pids)? GetFocusTarget()
    {
        var s = _sessions.Values.OrderByDescending(v => v.State).ThenByDescending(v => v.At).FirstOrDefault();
        return s == null ? null : (s.Hwnd, s.Pids);
    }

    private static TimeSpan TimeoutFor(ClaudeState state) => state switch
    {
        ClaudeState.Working => WorkingTimeout,
        ClaudeState.Waiting => WaitingTimeout,
        _ => DoneTimeout,
    };

    private void Recompute()
    {
        var state = _sessions.Count == 0 ? ClaudeState.None : _sessions.Values.Max(v => v.State);
        if (_sessions.Count > 0) _expiryTimer.Start(); else _expiryTimer.Stop();
        if (state == State) return;
        State = state;
        Changed?.Invoke(state);
    }

    private static string? GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
