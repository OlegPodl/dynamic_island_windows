using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>Источник «кто держит устройство». Start — подписка на события ОС; ActiveApps — текущий снимок.</summary>
internal interface ICaptureSource : IDisposable
{
    CaptureDevice Device { get; }
    /// <summary>Подписаться; changed зовётся из чужого потока на каждое изменение. false — источник недоступен.</summary>
    bool Start(Action changed);
    /// <summary>Имена приложений, которые держат устройство сейчас.</summary>
    IReadOnlyCollection<string> ActiveApps();
}

/// <summary>Имя приложения по pid: описание файла («Telegram Desktop»), иначе имя exe. Только PROCESS_QUERY_LIMITED_INFORMATION.</summary>
internal static class ProcessNames
{
    private static readonly int OwnPid = Environment.ProcessId;

    public static string? Of(uint pid)
    {
        if (pid == 0 || pid == OwnPid) return null;
        var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return null;
        string? path;
        try
        {
            var sb = new StringBuilder(1024);
            uint len = (uint)sb.Capacity;
            path = QueryFullProcessImageNameW(h, 0, sb, ref len) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
        var name = CaptureUse.DisplayName(path, root => new System.IO.DriveInfo(root).DriveType,
            p => FileVersionInfo.GetVersionInfo(p).FileDescription);
        return name == null ? null : CaptureUse.Key(name, path); // ключ с путём: подделка имени не сливается с настоящим
    }

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref uint size);
}

/// <summary>
/// Микрофон: активные сессии записи WASAPI на всех включённых устройствах записи (то же, что видит значок «микрофон
/// используется»). События: новая сессия (IAudioSessionNotification), смена состояния сессии (IAudioSessionEvents),
/// смена устройств (IMMNotificationClient). Ни таймеров, ни опроса.
/// </summary>
internal sealed class MicCaptureSource : ICaptureSource
{
    private const int eCapture = 1, DEVICE_STATE_ACTIVE = 1, CLSCTX_ALL = 0x17, AudioSessionStateActive = 1;
    private static readonly Guid IID_IAudioSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");

    private readonly object _gate = new();
    private readonly List<IAudioSessionManager2> _managers = new();
    private readonly List<(IAudioSessionControl Ctl, SessionEvents Ev)> _sessions = new();
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);
    private IMMDeviceEnumerator? _enum;
    private DeviceEvents? _devEvents;
    private SessionCreated? _created;
    private Action? _changed;
    private bool _disposed;

    public CaptureDevice Device => CaptureDevice.Microphone;

    public bool Start(Action changed)
    {
        lock (_gate)
        {
            _changed = changed;
            try
            {
                _enum = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                _devEvents = new DeviceEvents(this);
                _enum.RegisterEndpointNotificationCallback(_devEvents);
                _created = new SessionCreated(this);
                AttachDevices();
                return true;
            }
            catch (Exception ex) { Log.Write($"capture mic start failed: {ex.Message}"); DetachAll(); return false; }
        }
    }

    public IReadOnlyCollection<string> ActiveApps()
    {
        var apps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            if (_disposed) return apps;
            foreach (var m in _managers)
            {
                if (m.GetSessionEnumerator(out var en) != 0 || en == null) continue;
                try
                {
                    en.GetCount(out int n);
                    for (int i = 0; i < n; i++)
                    {
                        if (en.GetSession(i, out var s) != 0 || s == null) continue;
                        Watch(s); // сессия могла появиться, пока подписки не было
                        if (s is IAudioSessionControl2 s2 && s2.GetState(out int st) == 0 && st == AudioSessionStateActive
                            && s2.GetProcessId(out uint pid) == 0 && ProcessNames.Of(pid) is string name)
                            apps.Add(name);
                    }
                }
                finally { Release(en); }
            }
        }
        return apps;
    }

    private void AttachDevices()
    {
        if (_enum!.EnumAudioEndpoints(eCapture, DEVICE_STATE_ACTIVE, out var col) != 0 || col == null) return;
        try
        {
            col.GetCount(out int n);
            for (int i = 0; i < n; i++)
            {
                if (col.Item(i, out var dev) != 0 || dev == null) continue;
                try
                {
                    var iid = IID_IAudioSessionManager2;
                    if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var o) != 0 || o is not IAudioSessionManager2 m) continue;
                    _managers.Add(m);
                    // До регистрации уведомлений нужен GetSessionEnumerator (так требует WASAPI)
                    if (m.GetSessionEnumerator(out var en) == 0) Release(en);
                    m.RegisterSessionNotification(_created!);
                }
                finally { Release(dev); }
            }
        }
        finally { Release(col); }
    }

    private void Watch(IAudioSessionControl s)
    {
        string id = s is IAudioSessionControl2 s2 && s2.GetSessionInstanceIdentifier(out var sid) == 0 ? sid : "";
        if (id.Length == 0 || !_known.Add(id)) return;
        var ev = new SessionEvents(this);
        if (s.RegisterAudioSessionNotification(ev) == 0) _sessions.Add((s, ev));
        else _known.Remove(id);
    }

    private void OnSessionCreated(IAudioSessionControl s)
    {
        // В колбэке WASAPI не регистрируемся заново синхронно — уводим в пул
        ThreadPool.QueueUserWorkItem(_ =>
        {
            lock (_gate) { if (!_disposed) try { Watch(s); } catch (Exception ex) { Log.Write($"capture mic watch failed: {ex.Message}"); } }
            Raise();
        });
    }

    private void OnDevicesChanged() =>
        ThreadPool.QueueUserWorkItem(_ =>
        {
            lock (_gate)
            {
                if (_disposed || _enum == null) return;
                try { DetachSessions(); AttachDevices(); }
                catch (Exception ex) { Log.Write($"capture mic devices failed: {ex.Message}"); }
            }
            Raise();
        });

    private void Raise() { if (!_disposed) _changed?.Invoke(); }

    private void DetachSessions()
    {
        foreach (var (ctl, ev) in _sessions) { try { ctl.UnregisterAudioSessionNotification(ev); } catch { } Release(ctl); }
        _sessions.Clear();
        _known.Clear();
        foreach (var m in _managers) { try { m.UnregisterSessionNotification(_created!); } catch { } Release(m); }
        _managers.Clear();
    }

    private void DetachAll()
    {
        DetachSessions();
        if (_enum != null && _devEvents != null) try { _enum.UnregisterEndpointNotificationCallback(_devEvents); } catch { }
        Release(_enum); _enum = null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            DetachAll();
        }
    }

    private static void Release(object? o) { try { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); } catch { } }

    private sealed class SessionCreated : IAudioSessionNotification
    {
        private readonly MicCaptureSource _owner;
        public SessionCreated(MicCaptureSource owner) => _owner = owner;
        public int OnSessionCreated(IAudioSessionControl newSession) { _owner.OnSessionCreated(newSession); return 0; }
    }

    private sealed class SessionEvents : IAudioSessionEvents
    {
        private readonly MicCaptureSource _owner;
        public SessionEvents(MicCaptureSource owner) => _owner = owner;
        public int OnDisplayNameChanged(string n, ref Guid c) => 0;
        public int OnIconPathChanged(string p, ref Guid c) => 0;
        public int OnSimpleVolumeChanged(float v, bool m, ref Guid c) => 0;
        public int OnChannelVolumeChanged(uint n, IntPtr v, uint ch, ref Guid c) => 0;
        public int OnGroupingParamChanged(ref Guid g, ref Guid c) => 0;
        public int OnStateChanged(int s) { ThreadPool.QueueUserWorkItem(_ => _owner.Raise()); return 0; }
        public int OnSessionDisconnected(int r) { ThreadPool.QueueUserWorkItem(_ => _owner.Raise()); return 0; }
    }

    private sealed class DeviceEvents : IMMNotificationClient
    {
        private readonly MicCaptureSource _owner;
        public DeviceEvents(MicCaptureSource owner) => _owner = owner;
        public int OnDeviceStateChanged(string id, int state) { _owner.OnDevicesChanged(); return 0; }
        public int OnDeviceAdded(string id) { _owner.OnDevicesChanged(); return 0; }
        public int OnDeviceRemoved(string id) { _owner.OnDevicesChanged(); return 0; }
        public int OnDefaultDeviceChanged(int flow, int role, string? id) => 0;
        public int OnPropertyValueChanged(string id, PROPERTYKEY key) => 0;
    }

    // --- COM (mmdeviceapi.h / audiopolicy.h, SDK 10.0.26100) ---

    [StructLayout(LayoutKind.Sequential)] internal struct PROPERTYKEY { public Guid fmtid; public int pid; }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PROPERTYKEY key);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr groupingParam, uint flags, out IAudioSessionControl ctl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr groupingParam, uint flags, out IntPtr vol);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator en);
        [PreserveSig] int RegisterSessionNotification(IAudioSessionNotification n);
        [PreserveSig] int UnregisterSessionNotification(IAudioSessionNotification n);
        [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr n);
        [PreserveSig] int UnregisterDuckNotification(IntPtr n);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out IAudioSessionControl session);
    }

    [ComImport, Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionNotification
    {
        [PreserveSig] int OnSessionCreated(IAudioSessionControl newSession);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid ctx);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid ctx);
        [PreserveSig] int GetGroupingParam(out Guid g);
        [PreserveSig] int SetGroupingParam(ref Guid g, ref Guid ctx);
        [PreserveSig] int RegisterAudioSessionNotification(IAudioSessionEvents ev);
        [PreserveSig] int UnregisterAudioSessionNotification(IAudioSessionEvents ev);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        // COM-интероп не наследует методы базового интерфейса: IAudioSessionControl повторён первыми в vtable
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid ctx);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid ctx);
        [PreserveSig] int GetGroupingParam(out Guid g);
        [PreserveSig] int SetGroupingParam(ref Guid g, ref Guid ctx);
        [PreserveSig] int RegisterAudioSessionNotification(IAudioSessionEvents ev);
        [PreserveSig] int UnregisterAudioSessionNotification(IAudioSessionEvents ev);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [ComImport, Guid("24918ACC-64B3-37C1-8CA9-74A66E9957A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEvents
    {
        [PreserveSig] int OnDisplayNameChanged([MarshalAs(UnmanagedType.LPWStr)] string newDisplayName, ref Guid ctx);
        [PreserveSig] int OnIconPathChanged([MarshalAs(UnmanagedType.LPWStr)] string newIconPath, ref Guid ctx);
        [PreserveSig] int OnSimpleVolumeChanged(float newVolume, [MarshalAs(UnmanagedType.Bool)] bool newMute, ref Guid ctx);
        [PreserveSig] int OnChannelVolumeChanged(uint count, IntPtr volumes, uint changed, ref Guid ctx);
        [PreserveSig] int OnGroupingParamChanged(ref Guid newGrouping, ref Guid ctx);
        [PreserveSig] int OnStateChanged(int newState);
        [PreserveSig] int OnSessionDisconnected(int reason);
    }
}

/// <summary>
/// Камера: монитор активности сенсоров Media Foundation (MFCreateSensorActivityMonitor, Windows 10 2004+) — ОС сама
/// сообщает, какие процессы стримят с камеры. Ни таймеров, ни опроса; Stop снимает монитор.
/// </summary>
internal sealed class CameraCaptureSource : ICaptureSource
{
    private const uint MF_VERSION = 0x00020070, MFSTARTUP_LITE = 1;

    private readonly object _gate = new();
    private IMFSensorActivityMonitor? _monitor;
    private ReportCallback? _cb;
    private HashSet<string> _apps = new(StringComparer.OrdinalIgnoreCase);
    private Action? _changed;
    private bool _mfStarted, _disposed;

    public CaptureDevice Device => CaptureDevice.Camera;

    public bool Start(Action changed)
    {
        lock (_gate)
        {
            _changed = changed;
            try
            {
                _mfStarted = MFStartup(MF_VERSION, MFSTARTUP_LITE) == 0;
                _cb = new ReportCallback(this);
                int hr = MFCreateSensorActivityMonitor(_cb, out var mon);
                if (hr != 0 || mon == null) { Log.Write($"capture camera monitor hr=0x{hr:X8}"); Stop(); return false; }
                _monitor = mon;
                hr = mon.Start();
                if (hr != 0) { Log.Write($"capture camera start hr=0x{hr:X8}"); Stop(); return false; }
                return true;
            }
            catch (Exception ex) { Log.Write($"capture camera start failed: {ex.Message}"); Stop(); return false; }
        }
    }

    public IReadOnlyCollection<string> ActiveApps() { lock (_gate) return new List<string>(_apps); }

    private void OnReport(IMFSensorActivitiesReport report)
    {
        var apps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            report.GetCount(out uint n);
            for (uint i = 0; i < n; i++)
            {
                if (report.GetActivityReport(i, out var r) != 0 || r == null) continue;
                try
                {
                    r.GetProcessCount(out uint pc);
                    for (uint j = 0; j < pc; j++)
                    {
                        if (r.GetProcessActivity(j, out var pa) != 0 || pa == null) continue;
                        try
                        {
                            if (pa.GetStreamingState(out int streaming) == 0 && streaming != 0
                                && pa.GetProcessId(out uint pid) == 0 && ProcessNames.Of(pid) is string name)
                                apps.Add(name);
                        }
                        finally { Release(pa); }
                    }
                }
                finally { Release(r); }
            }
        }
        catch (Exception ex) { Log.Write($"capture camera report failed: {ex.Message}"); return; }
        bool changed;
        lock (_gate)
        {
            if (_disposed) return;
            changed = !apps.SetEquals(_apps);
            _apps = apps;
        }
        if (changed) ThreadPool.QueueUserWorkItem(_ => { if (!_disposed) _changed?.Invoke(); });
    }

    private void Stop()
    {
        if (_monitor != null) { try { _monitor.Stop(); } catch { } Release(_monitor); _monitor = null; }
        if (_mfStarted) { MFShutdown(); _mfStarted = false; }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }
    }

    private static void Release(object? o) { try { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); } catch { } }

    private sealed class ReportCallback : IMFSensorActivitiesReportCallback
    {
        private readonly CameraCaptureSource _owner;
        public ReportCallback(CameraCaptureSource owner) => _owner = owner;
        public int OnActivitiesReport(IMFSensorActivitiesReport report) { _owner.OnReport(report); return 0; }
    }

    // --- COM (mfidl.h, SDK 10.0.26100) ---

    [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfsensorgroup.dll")]
    private static extern int MFCreateSensorActivityMonitor(IMFSensorActivitiesReportCallback callback, out IMFSensorActivityMonitor monitor);

    [ComImport, Guid("D0CEF145-B3F4-4340-A2E5-7A5080CA05CB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorActivityMonitor
    {
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
    }

    [ComImport, Guid("DE5072EE-DBE3-46DC-8A87-B6F631194751"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorActivitiesReportCallback
    {
        [PreserveSig] int OnActivitiesReport(IMFSensorActivitiesReport report);
    }

    [ComImport, Guid("683F7A5E-4A19-43CD-B1A9-DBF4AB3F7777"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorActivitiesReport
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetActivityReport(uint index, out IMFSensorActivityReport report);
        [PreserveSig] int GetActivityReportByDeviceName([MarshalAs(UnmanagedType.LPWStr)] string name, out IMFSensorActivityReport report);
    }

    [ComImport, Guid("3E8C4BE1-A8C2-4528-90DE-2851BDE5FEAD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorActivityReport
    {
        [PreserveSig] int GetFriendlyName(IntPtr name, uint cch, out uint written);
        [PreserveSig] int GetSymbolicLink(IntPtr link, uint cch, out uint written);
        [PreserveSig] int GetProcessCount(out uint count);
        [PreserveSig] int GetProcessActivity(uint index, out IMFSensorProcessActivity activity);
    }

    [ComImport, Guid("39DC7F4A-B141-4719-813C-A7F46162A2B8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorProcessActivity
    {
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int GetStreamingState(out int streaming);
        [PreserveSig] int GetStreamingMode(out int mode);
        [PreserveSig] int GetReportTime(out long fileTime);
    }
}
