using System.Collections.Generic;
using System.IO;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv181Tests
{
    private static string Src(params string[] p)
    {
        var d = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "Interop", "AppVolume.cs"))) d = d.Parent;
        return File.ReadAllText(Path.Combine(d!.FullName, Path.Combine(p)));
    }

    [Fact] public void Key_TrimsAndLowers() => Assert.Equal("ru.yandex.desktop.music", AppVolumeMemory.Key("  Ru.Yandex.Desktop.Music "));

    [Fact] public void Remember_Then_Recall_CaseInsensitiveKey()
    {
        var m = new Dictionary<string, float>();
        AppVolumeMemory.Remember(m, "Spotify.exe", 0.3f);
        Assert.Equal(0.3f, AppVolumeMemory.Recall(m, "SPOTIFY.EXE"));
    }

    [Fact] public void Remember_ZeroClampedToMinimum_NotSilence()
    {
        var m = new Dictionary<string, float>();
        AppVolumeMemory.Remember(m, "a", 0f);
        Assert.Equal(0.01f, AppVolumeMemory.Recall(m, "a"));
    }

    [Fact] public void Remember_Garbage_Ignored()
    {
        var m = new Dictionary<string, float>();
        AppVolumeMemory.Remember(m, "a", float.NaN);
        AppVolumeMemory.Remember(m, "", 0.5f);
        AppVolumeMemory.Remember(m, null, 0.5f);
        Assert.Empty(m);
    }

    [Fact] public void Remember_AboveOne_Clamped()
    {
        var m = new Dictionary<string, float>();
        AppVolumeMemory.Remember(m, "a", 7f);
        Assert.Equal(1f, AppVolumeMemory.Recall(m, "a"));
    }

    [Fact] public void Remember_CapEvictsOldest()
    {
        var m = new Dictionary<string, float>();
        for (int i = 0; i < AppVolumeMemory.MaxApps + 5; i++) AppVolumeMemory.Remember(m, "app" + i, 0.5f);
        Assert.Equal(AppVolumeMemory.MaxApps, m.Count);
        Assert.Null(AppVolumeMemory.Recall(m, "app0"));
        Assert.NotNull(AppVolumeMemory.Recall(m, "app" + (AppVolumeMemory.MaxApps + 4)));
    }

    [Fact] public void Recall_Missing_OrBroken_Null()
    {
        Assert.Null(AppVolumeMemory.Recall(null, "a"));
        Assert.Null(AppVolumeMemory.Recall(new Dictionary<string, float> { ["a"] = float.NaN }, "a"));
        Assert.Null(AppVolumeMemory.Recall(new Dictionary<string, float> { ["a"] = -1f }, "a"));
        Assert.Null(AppVolumeMemory.Recall(new Dictionary<string, float>(), "a"));
    }

    [Fact] public void ShouldRestore_OncePerSession()
    {
        var seen = new HashSet<string>();
        Assert.True(AppVolumeMemory.ShouldRestore(0.4f, seen, "s1", true, false));
        Assert.False(AppVolumeMemory.ShouldRestore(0.4f, seen, "s1", true, false)); // тот же экземпляр: ползунок/микшер не перебиваем
        Assert.True(AppVolumeMemory.ShouldRestore(0.4f, seen, "s2", true, false));
    }

    [Fact] public void ShouldRestore_ActivePlayingSessionAtAttach_NotTouched()
    {
        var seen = new HashSet<string>();
        Assert.False(AppVolumeMemory.ShouldRestore(0.4f, seen, "s1", created: false, active: true)); // звучит — микшер Windows не перетираем
        Assert.False(AppVolumeMemory.ShouldRestore(0.4f, seen, "s1", created: true, active: false)); // и позже не возвращаем: уже «видели»
    }

    [Fact] public void ShouldRestore_InactiveAtAttach_Restored() =>
        Assert.True(AppVolumeMemory.ShouldRestore(0.4f, new HashSet<string>(), "s1", created: false, active: false));

    [Fact] public void ShouldRestore_NewlyCreated_RestoredEvenIfActive() =>
        Assert.True(AppVolumeMemory.ShouldRestore(0.4f, new HashSet<string>(), "s1", created: true, active: true));

    [Fact] public void ShouldRestore_NoSavedOrNoId_False()
    {
        var seen = new HashSet<string>();
        Assert.False(AppVolumeMemory.ShouldRestore(null, seen, "s1", true, false));
        Assert.False(AppVolumeMemory.ShouldRestore(0.4f, seen, "", true, false));
    }

    [Fact] public void Settings_Roundtrip_AndDefaultOn()
    {
        var s = new AppSettings();
        Assert.True(s.RememberAppVolume);
        s.AppVolumes = new Dictionary<string, float> { ["a"] = 0.25f };
        var back = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(s.ToJson())!;
        Assert.Equal(0.25f, back.AppVolumes!["a"]);
    }

    // связка с COM/UI проверяется по тексту (без живого звука)
    [Fact] public void AppVolume_RestoresOnRescan_NoPolling()
    {
        var s = Src("Interop", "AppVolume.cs");
        Assert.Contains("TryRestore(entry, c2, created);", s);
        Assert.Contains("AppVolumeMemory.ShouldRestore(_restore, _restored, id ?? \"\", created, active)", s);
        Assert.Contains("Rescan(true)", s);
        Assert.Contains("if (!ours) _o.RaiseExternal();", s);
        Assert.Contains("var ctx = OurCtx; ok &= live[i].Vol!.SetMasterVolume", s);
        Assert.Contains("_restored.Clear()", s);
        Assert.DoesNotContain("Timer", s);
    }

    [Fact] public void Ui_SavesOnSlider_AndSetsRestoreOnAttach()
    {
        var s = Src("UI", "IslandWindow.Volume.cs");
        Assert.Contains("RememberVolume(v);", s);
        Assert.Contains("AppVolumeMemory.Remember(_settings.AppVolumes, _volumeAumid, v)", s);
        Assert.Contains("_appVolume.SetRestoreLevel(", s);
        Assert.Contains("|| WantVolumeRestore", s);
        Assert.Contains("_appVolume.ExternalChanged += OnAppVolumeExternal;", s);
        Assert.Contains("volume > 0f) RememberVolume(volume)", s);
        Assert.Contains("_settings.RememberAppVolume", s);
        Assert.Contains("if (_volDirty) { _volDirty = false; try { _settings.Save(); }", s);
    }

    private static AudioProc Yam(string exe = "Яндекс Музыка.exe", string root = "Яндекс Музыка.exe") => new(10, exe, 9, root, null);

    [Fact] public void LevelFor_YandexMusicChild_GetsSavedLevel()
    {
        var saved = new[] { new KeyValuePair<string, float>("ru.yandex.desktop.music", 0.4f) };
        Assert.Equal(0.4f, AppVolumeMemory.LevelFor(saved, Yam()));
    }

    [Fact] public void LevelFor_OtherApp_Null()
    {
        var saved = new[] { new KeyValuePair<string, float>("ru.yandex.desktop.music", 0.4f) };
        Assert.Null(AppVolumeMemory.LevelFor(saved, new AudioProc(1, "spotify.exe", 1, "spotify.exe", null)));
        Assert.Null(AppVolumeMemory.LevelFor(System.Array.Empty<KeyValuePair<string, float>>(), Yam()));
    }

    [Fact] public void LevelFor_BrokenLevel_Skipped()
    {
        var saved = new[] { new KeyValuePair<string, float>("ru.yandex.desktop.music", float.NaN) };
        Assert.Null(AppVolumeMemory.LevelFor(saved, Yam()));
    }

    [Fact] public void Restorer_WiredWithoutMediaAndWithoutPolling()
    {
        var a = Src("Interop", "AppVolume.cs");
        Assert.Contains("if (_o._watchOnly) { try { _o.RestoreCreated(newSession); }", a);
        Assert.Contains("AppVolumeMemory.LevelFor(saved, proc)", a);
        var u = Src("UI", "IslandWindow.Volume.cs");
        Assert.Contains("_volRestorer.SetSaved(", u);
        Assert.Contains("r.WatchForRestore()", u);
        Assert.Contains("EnsureVolumeRestorer();\n        try", u.Replace("\r\n", "\n"));
        Assert.Contains("EnsureVolumeRestorer();", Src("UI", "IslandWindow.HubEdit.cs"));
        Assert.Contains("DisposeVolumeRestorer();", Src("UI", "IslandWindow.xaml.cs"));
    }

    [Fact] public void Restorer_UsesSinglePid_NotFullSnapshot()
    {
        var a = Src("Interop", "AppVolume.cs");
        var m = a.Substring(a.IndexOf("private void RestoreCreated", System.StringComparison.Ordinal));
        m = m.Substring(0, m.IndexOf("/// <summary>Привязаться", System.StringComparison.Ordinal));
        Assert.Contains("ProcessTable.DescribeOne(pid)", m);
        Assert.DoesNotContain("Snapshot()", m);
    }

    [Fact] public void Restorer_CopiesDictOnlyOnChange()
    {
        var u = Src("UI", "IslandWindow.Volume.cs");
        Assert.Contains("if (_volSentRev == _volRev) return;", u);
        Assert.Contains("_volRev++;", u);
    }

    [Fact] public void DescribeOne_CurrentProcess_HasExeName()
    {
        var p = DynamicIsland.Interop.AppVolume.ProcessTable.DescribeOne(System.Environment.ProcessId);
        Assert.Equal(System.Environment.ProcessId, p.Pid);
        Assert.False(string.IsNullOrEmpty(p.Exe));
        Assert.EndsWith(".exe", p.Exe, System.StringComparison.OrdinalIgnoreCase);
    }

    [Fact] public void DescribeOne_UnknownPid_EmptyExe() =>
        Assert.Equal("", DynamicIsland.Interop.AppVolume.ProcessTable.DescribeOne(999999).Exe);

    [Fact] public void ReplacedSettings_BumpsRevision()
    {
        var h = Src("UI", "IslandWindow.HubEdit.cs").Replace("\r\n", "\n");
        Assert.Contains("_volRev++; // подменённые настройки", h);
        Assert.True(h.IndexOf("_volRev++;", System.StringComparison.Ordinal) < h.IndexOf("EnsureVolumeRestorer();", System.StringComparison.Ordinal));
    }

    [Fact] public void LogLines_Format()
    {
        Assert.Equal("volume watch ok=True", AppVolumeMemory.WatchLine(true));
        Assert.Equal("volume restore exe=Яндекс Музыка.exe pid=5 level=0.40 ok=True",
            AppVolumeMemory.RestoreLine("Яндекс Музыка.exe", 5, 0.4f, true).Replace(',', '.'));
    }

    [Fact] public void Watch_EnumeratesAndKeepsEnumerator()
    {
        var a = Src("Interop", "AppVolume.cs");
        var w = a.Substring(a.IndexOf("public bool WatchForRestore()", System.StringComparison.Ordinal));
        w = w.Substring(0, w.IndexOf("private void RestoreCreated", System.StringComparison.Ordinal));
        Assert.Contains("mgr.GetSessionEnumerator(out var keep)", w);
        Assert.Contains("SetKeepEnum(keep)", w);
        Assert.Contains("finally { SetKeepEnum(en); }", a); // Rescan не отпускает перечислитель
        Assert.Contains("Release(ke);", a);                 // Detach отпускает
        Assert.Contains("Log.Write(AppVolumeMemory.RestoreLine(", a);
    }

    [Fact] public void SkipLine_Format() =>
        Assert.Equal("volume restore skip reason=no-match pid=7 exe=a.exe root=b.exe", AppVolumeMemory.SkipLine("no-match", 7, "a.exe", "b.exe"));

    [Fact] public void RestoreCreated_LogsEveryExit()
    {
        var a = Src("Interop", "AppVolume.cs");
        var m = a.Substring(a.IndexOf("private void RestoreCreated", System.StringComparison.Ordinal));
        m = m.Substring(0, m.IndexOf("private void SetKeepEnum", System.StringComparison.Ordinal));
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(m, @"return; \}").Count); // 4 выхода — у каждого журнал
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(m, @"SkipLine\(").Count);
        Assert.Contains("volume restore failed", a);
    }

    [Fact] public void SetKeepEnum_AfterDetach_ReleasesInsteadOfKeeping()
    {
        var a = Src("Interop", "AppVolume.cs");
        var m = a.Substring(a.IndexOf("private void SetKeepEnum", System.StringComparison.Ordinal));
        m = m.Substring(0, m.IndexOf("\n    }", System.StringComparison.Ordinal));
        Assert.Contains("detached = _mgr == null;", m);
        Assert.Contains("_keepEnum = detached ? null : en;", m);
        Assert.Contains("if (detached) Release(en);", m);
    }
}
