using System.Collections.Generic;
using System.Text.Json;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class ClaudeStatusServiceTests
{
    private static JsonElement Ev(string name, string session = "s1", string? notificationType = null, string? message = null)
    {
        var obj = new Dictionary<string, string> { ["hook_event_name"] = name, ["session_id"] = session };
        if (notificationType != null) obj["notification_type"] = notificationType;
        if (message != null) obj["message"] = message;
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(obj));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void UserPromptSubmit_IsWorking()
    {
        var s = new ClaudeStatusService();
        s.HandleHook(Ev("UserPromptSubmit"));
        Assert.Equal(ClaudeState.Working, s.State);
    }

    [Fact]
    public void PermissionNotification_IsWaiting()
    {
        var s = new ClaudeStatusService();
        s.HandleHook(Ev("UserPromptSubmit"));
        s.HandleHook(Ev("Notification", notificationType: "permission_prompt"));
        Assert.Equal(ClaudeState.Waiting, s.State);
    }

    [Fact]
    public void OldNotificationWithoutType_PermissionMessage_IsWaiting()
    {
        var s = new ClaudeStatusService();
        s.HandleHook(Ev("Notification", message: "Claude needs your permission to use Bash"));
        Assert.Equal(ClaudeState.Waiting, s.State);
    }

    [Fact]
    public void OtherNotification_DoesNotChangeState()
    {
        var s = new ClaudeStatusService();
        s.HandleHook(Ev("UserPromptSubmit"));
        s.HandleHook(Ev("Notification", notificationType: "auth_success"));
        Assert.Equal(ClaudeState.Working, s.State);
    }

    [Fact]
    public void Stop_IsDone()
    {
        var s = new ClaudeStatusService();
        s.HandleHook(Ev("UserPromptSubmit"));
        s.HandleHook(Ev("Stop"));
        Assert.Equal(ClaudeState.Done, s.State);
    }

    [Fact]
    public void SessionEnd_RemovesSession()
    {
        var s = new ClaudeStatusService();
        var changes = new List<ClaudeState>();
        s.Changed += changes.Add;
        s.HandleHook(Ev("UserPromptSubmit"));
        s.HandleHook(Ev("SessionEnd"));
        Assert.Equal(ClaudeState.None, s.State);
        Assert.Null(s.GetFocusTarget());
        Assert.Equal(new[] { ClaudeState.Working, ClaudeState.None }, changes);
    }

    [Fact]
    public void SeveralSessions_MostUrgentWins()
    {
        var s = new ClaudeStatusService();
        s.HandleHook(Ev("Stop", "done"));
        s.HandleHook(Ev("UserPromptSubmit", "work"));
        Assert.Equal(ClaudeState.Working, s.State);

        s.HandleHook(Ev("Notification", "wait", notificationType: "permission_prompt"));
        Assert.Equal(ClaudeState.Waiting, s.State);

        s.HandleHook(Ev("SessionEnd", "wait"));
        Assert.Equal(ClaudeState.Working, s.State);

        s.HandleHook(Ev("Stop", "work"));
        Assert.Equal(ClaudeState.Done, s.State);

        s.DismissDone();
        Assert.Equal(ClaudeState.None, s.State);
    }

    [Fact]
    public void NonObjectEvent_IsIgnored()
    {
        var s = new ClaudeStatusService();
        using var doc = JsonDocument.Parse("\"garbage\"");
        s.HandleHook(doc.RootElement.Clone());
        Assert.Equal(ClaudeState.None, s.State);
    }
}
