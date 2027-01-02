using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using DynamicIsland.Core;

namespace DynamicIsland.Interop;

/// <summary>
/// громкость приложения текущего медиа-сеанса через аудиосессии WASAPI (ISimpleAudioVolume).
/// Приложение задаётся SMTC SourceAppUserModelId; у браузеров звук в дочернем процессе — сопоставление по цепочке родителей
/// и package family (см. AppVolumeMatch). Подписка на события сессий без опроса; в простое работы нет.
/// Вызывать из одного потока (UI); события приходят из потока COM.
/// </summary>
internal sealed class AppVolume : IDisposable
{
    private sealed class Entry
    {
        public IAudioSessionControl2? Ctl;
        public ISimpleAudioVolume? Vol;
        public IAudioMeterInformation? Meter;
        public Events? Cb;
        public AudioProc Proc;
    }

    private readonly object _gate = new();
    private readonly List<Entry> _entries = new();
    private IAudioSessionManager2? _mgr;
    private SessionCreated? _created;
    private string _aumid = "";
    private float? _restore;                                   // TV-181: запомненный уровень, который возвращаем новым сессиям приложения
    private readonly HashSet<string> _restored = new();          // экземпляры сессий, уже виденные привязкой (уровень возвращается только при первой встрече)
    /// <summary>Метка наших записей громкости: эхо OnSimpleVolumeChanged с ней — не действие пользователя в микшере.</summary>
    internal static readonly Guid OurCtx = new("6c1f4b2e-5a0d-4e0e-9a51-1d81e7a1c181");
    private string? _hashStem; // TV-175: exe браузера для AUMID-хэша, найден по окну

    /// <summary>Громкость 0..1 и «без звука» приложения. Не в UI-потоке.</summary>
    public event Action<float, bool>? Changed;

    /// <summary>Громкость приложения изменил не мы (микшер Windows, само приложение), 0..1. Не в UI-потоке.</summary>
    public event Action<float>? ExternalChanged;

    /// <summary>Уровень 0..1, который вернуть каждой новой аудиосессии приложения (null — не возвращать). Задать до Attach.</summary>
    public void SetRestoreLevel(float? level) { lock (_gate) { _restore = level; } }

    private KeyValuePair<string, float>[] _saved = Array.Empty<KeyValuePair<string, float>>();
    private bool _watchOnly;
    private IAudioSessionEnumerator? _keepEnum; // WASAPI шлёт OnSessionCreated, только пока менеджер «перечислен» и перечислитель жив: держим его до Detach

    /// <summary>TV-181: запомненные уровни (AUMID → 0..1) для режима <see cref="WatchForRestore"/>; безопасно из любого потока.</summary>
    public void SetSaved(IEnumerable<KeyValuePair<string, float>> saved)
    {
        var a = new List<KeyValuePair<string, float>>(saved).ToArray();
        lock (_gate) { _saved = a; }
    }

    /// <summary>
    /// TV-181: режим «только возврат уровня». Подписка на появление любой аудиосессии на устройстве по умолчанию (без опроса):
    /// новая сессия приложения из <see cref="SetSaved"/> получает запомненный уровень сразу при создании — раньше, чем приложение начнёт играть
    /// и раньше, чем пилюля увидит медиа-сеанс. Работает независимо от <see cref="Attach"/>.
    /// </summary>
    public bool WatchForRestore()
    {
        Detach();
        IMMDeviceEnumerator? en = null; IMMDevice? dev = null;
        try
        {
            en = (IMMDeviceEnumerator)ComFactory.CreateDeviceEnumerator();
            if (en.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev == null) return false;
            var iid = typeof(IAudioSessionManager2).GUID;
            if (dev.Activate(ref iid, 23, IntPtr.Zero, out var obj) != 0) return false;
            var mgr = (IAudioSessionManager2)obj;
            var created = new SessionCreated(this);
            lock (_gate) { _mgr = mgr; _created = created; _watchOnly = true; }
            mgr.RegisterSessionNotification(created);
            if (mgr.GetSessionEnumerator(out var keep) == 0 && keep != null) SetKeepEnum(keep); // без этого уведомления о новых сессиях не приходят
            Log.Write(AppVolumeMemory.WatchLine(true));
            return true;
        }
        catch { Detach(); return false; }
        finally
        {
            if (dev != null) Marshal.ReleaseComObject(dev);
            if (en != null) Marshal.ReleaseComObject(en);
        }
    }

    /// <summary>Новая сессия (из потока COM): если её приложение есть среди запомненных — вернуть уровень. Самой сессией владеет COM — не освобождаем.</summary>
    private void RestoreCreated(IAudioSessionControl newSession)
    {
        KeyValuePair<string, float>[] saved;
        lock (_gate) { saved = _saved; }
        if (saved.Length == 0) { Log.Write(AppVolumeMemory.SkipLine("no-saved", 0, "", "")); return; }
        if (newSession is not IAudioSessionControl2 c2 || newSession is not ISimpleAudioVolume vol) { Log.Write(AppVolumeMemory.SkipLine("no-interface", 0, "", "")); return; }
        int hp = c2.GetProcessId(out uint rawPid);
        if (AppVolumeMatch.PidFromHr(hp, rawPid) is not int pid) { Log.Write(AppVolumeMemory.SkipLine($"no-pid hr={hp}", (int)rawPid, "", "")); return; }
        var proc = ProcessTable.DescribeOne(pid); // один pid и цепочка его родителей, без снимка всех процессов
        if (AppVolumeMemory.LevelFor(saved, proc) is not float level) { Log.Write(AppVolumeMemory.SkipLine("no-match", pid, proc.Exe, proc.RootExe)); return; }
        var ctx = OurCtx;
        int hr = vol.SetMasterVolume(level, ref ctx);
        Log.Write(AppVolumeMemory.RestoreLine(proc.RootExe.Length > 0 ? proc.RootExe : proc.Exe, pid, level, hr == 0));
    }

    private void SetKeepEnum(IAudioSessionEnumerator en)
    {
        IAudioSessionEnumerator? old;
        bool detached;
        lock (_gate)
        {
            detached = _mgr == null; // Detach уже отработал: перечислитель не храним — иначе COM-объект не освободится
            old = _keepEnum;
            _keepEnum = detached ? null : en;
        }
        if (detached) Release(en);
        if (old != null && !ReferenceEquals(old, en)) Release(old);
    }

    /// <summary>Привязаться к приложению. false — устройства нет или у приложения сейчас нет аудиосессии (подписка на появление остаётся).</summary>
    public bool Attach(string aumid, out float volume, out bool muted)
    {
        Detach();
        volume = 0; muted = false;
        lock (_gate) { _aumid = aumid ?? ""; _hashStem = null; }
        lock (_gate) { _restored.Clear(); }
        if (string.IsNullOrWhiteSpace(_aumid)) return false;
        IMMDeviceEnumerator? en = null; IMMDevice? dev = null;
        try
        {
            en = (IMMDeviceEnumerator)ComFactory.CreateDeviceEnumerator();
            if (en.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev == null) return false;
            var iid = typeof(IAudioSessionManager2).GUID;
            if (dev.Activate(ref iid, 23, IntPtr.Zero, out var obj) != 0) return false;
            var mgr = (IAudioSessionManager2)obj;
            var created = new SessionCreated(this);
            lock (_gate) { _mgr = mgr; _created = created; }
            mgr.RegisterSessionNotification(created);
            Rescan(false);
            return Read(out volume, out muted);
        }
        catch { Detach(); return false; }
        finally
        {
            if (dev != null) Marshal.ReleaseComObject(dev);
            if (en != null) Marshal.ReleaseComObject(en);
        }
    }

    /// <summary>Текущая громкость приложения (самая громкая из его сессий). false — сессий нет.</summary>
    public bool Read(out float volume, out bool muted)
    {
        volume = 0; muted = false;
        lock (_gate)
        {
            var vols = new List<float>(); var mutes = new List<bool>();
            foreach (var e in _entries)
            {
                try
                {
                    if (e.Vol!.GetMasterVolume(out var v) == 0 && e.Vol.GetMute(out var m) == 0) { vols.Add(v); mutes.Add(m); }
                }
                catch { }
            }
            if (vols.Count == 0) return false;
            volume = AppVolumeMatch.Combine(vols);
            muted = AppVolumeMatch.CombineMuted(mutes);
            return true;
        }
    }

    /// <summary>
    /// Текущий уровень звука приложения 0..1 (пик самой громкой из его сессий, как слышит человек; сессия «без звука» даёт 0).
    /// Без своего потока и опроса: вызывающий зовёт из своего таймера. 0 — сессий нет или звука нет. Привязка (Attach) должна быть активна.
    /// </summary>
    public float GetAudioLevel()
    {
        lock (_gate)
        {
            if (_entries.Count == 0) return 0f;
            var peaks = new List<float>(_entries.Count);
            foreach (var e in _entries)
            {
                try { if (e.Meter != null && e.Meter.GetPeakValue(out var p) == 0) peaks.Add(p); } catch { }
            }
            return AppVolumeMatch.CombineLevel(peaks);
        }
    }

    /// <summary>Установить громкость приложения 0..1 (относительные уровни сессий сохраняются). false — сессий нет или запись не удалась.</summary>
    public bool SetVolume(float level)
    {
        lock (_gate)
        {
            var cur = new List<float>(); var live = new List<Entry>();
            foreach (var e in _entries)
            {
                try { if (e.Vol!.GetMasterVolume(out var v) == 0) { cur.Add(v); live.Add(e); } } catch { }
            }
            if (live.Count == 0) return false;
            var next = AppVolumeMatch.Scale(cur, level);
            bool ok = true;
            for (int i = 0; i < live.Count; i++)
            {
                try { var ctx = OurCtx; ok &= live[i].Vol!.SetMasterVolume(next[i], ref ctx) == 0; } catch { ok = false; }
            }
            return ok;
        }
    }

    /// <summary>Включить/выключить «без звука» у всех сессий приложения.</summary>
    public bool SetMute(bool mute)
    {
        lock (_gate)
        {
            if (_entries.Count == 0) return false;
            bool ok = true;
            foreach (var e in _entries)
            {
                try { var ctx = OurCtx; ok &= e.Vol!.SetMute(mute, ref ctx) == 0; } catch { ok = false; }
            }
            return ok;
        }
    }

    private void Rescan(bool created)
    {
        var mgr = _mgr;
        if (mgr == null) return;
        var procs = ProcessTable.Snapshot();
        string? stem = null;
        string aumid; bool have;
        lock (_gate) { aumid = _aumid; have = _hashStem != null; }
        if (!have && AppVolumeMatch.IsHashAumid(aumid))
        {
            try
            {
                var hw = WindowFinder.FindByAppId(aumid, null);
                if (hw != IntPtr.Zero)
                {
                    var d = procs.Describe((int)WindowFinder.GetProcessId(hw));
                    var st = AppVolumeMatch.StemOfExe(d.RootExe);
                    if (st.Length == 0) st = AppVolumeMatch.StemOfExe(d.Exe);
                    if (st.Length > 0) stem = st;
                }
            }
            catch { }
        }
        lock (_gate)
        {
            // Detach мог отработать, пока снимали таблицу процессов: не подписываемся заново на отвязанное
            if (!IsCurrent(_mgr, mgr)) return;
            // TV-175b: стебель пишется только под замком и только если это ещё та же привязка (тот же mgr и AUMID)
            if (stem != null && _aumid == aumid) _hashStem = stem;
            ClearEntries();
            if (mgr.GetSessionEnumerator(out var en) != 0 || en == null) return;
            try
            {
                en.GetCount(out int n);
                for (int i = 0; i < n; i++)
                {
                    IAudioSessionControl? c = null;
                    try
                    {
                        if (en.GetSession(i, out c) != 0 || c is not IAudioSessionControl2 c2) { Release(c); continue; }
                        int hp = c2.GetProcessId(out uint rawPid);
                        if (AppVolumeMatch.PidFromHr(hp, rawPid) is not int pid) { Release(c); continue; }
                        var proc = procs.Describe((int)pid);
                        if (!AppVolumeMatch.Matches(_aumid, proc, _hashStem)) { Release(c); continue; }
                        var entry = new Entry { Ctl = c2, Vol = c as ISimpleAudioVolume, Proc = proc };
                        entry.Meter = c as IAudioMeterInformation;
                        if (entry.Vol == null) { Release(c); continue; }
                        TryRestore(entry, c2, created);
                        entry.Cb = new Events(this);
                        c2.RegisterAudioSessionNotification(entry.Cb);
                        _entries.Add(entry);
                    }
                    catch { Release(c); }
                }
            }
            finally { SetKeepEnum(en); }
        }
    }

    /// <summary>TV-181: новая сессия приложения получает запомненную громкость (под замком _gate, один раз на экземпляр сессии).</summary>
    private void TryRestore(Entry e, IAudioSessionControl2 c2, bool created)
    {
        try
        {
            string id = ""; bool active = false;
            c2.GetSessionInstanceIdentifier(out id);
            if (c2.GetState(out int st) == 0) active = st == 1; // AudioSessionStateActive: уже звучит — не трогаем (кроме только что созданной)
            if (!AppVolumeMemory.ShouldRestore(_restore, _restored, id ?? "", created, active)) return;
            var ctx = OurCtx;
            e.Vol!.SetMasterVolume(_restore!.Value, ref ctx);
        }
        catch { }
    }

    private static void Release(object? o) { try { if (o != null) Marshal.ReleaseComObject(o); } catch { } }

    private void ClearEntries()
    {
        foreach (var e in _entries)
        {
            try { if (e.Ctl != null && e.Cb != null) e.Ctl.UnregisterAudioSessionNotification(e.Cb); } catch { }
            Release(e.Ctl);
        }
        _entries.Clear();
    }

    private void RaiseExternal()
    {
        try { if (Read(out var v, out _)) ExternalChanged?.Invoke(v); } catch { }
    }

    private void RaiseChanged()
    {
        try { if (Read(out var v, out var m)) Changed?.Invoke(v, m); } catch { }
    }

    public void Detach()
    {
        IAudioSessionManager2? mgr; SessionCreated? created;
        lock (_gate)
        {
            mgr = _mgr; created = _created;
            _mgr = null; _created = null; _watchOnly = false; // сначала отвязать под замком: Rescan из потока COM после этого ничего не подпишет
            ClearEntries();
        }
        try { if (mgr != null && created != null) mgr.UnregisterSessionNotification(created); } catch { }
        IAudioSessionEnumerator? ke;
        lock (_gate) { ke = _keepEnum; _keepEnum = null; }
        Release(ke);
        Release(mgr);
    }

    /// <summary>Менеджер, с которым начали Rescan, всё ещё привязан (не null и не заменён Detach/Attach).</summary>
    internal static bool IsCurrent(object? current, object? mine) => current != null && ReferenceEquals(current, mine);

    public void Dispose() => Detach();

    private sealed class SessionCreated : IAudioSessionNotification
    {
        private readonly AppVolume _o;
        public SessionCreated(AppVolume o) => _o = o;
        public int OnSessionCreated(IAudioSessionControl newSession)
        {
            // Приложение открыло новую сессию (вкладка заиграла): пересобрать список и сообщить громкость
            if (_o._watchOnly) { try { _o.RestoreCreated(newSession); } catch (Exception ex) { Log.Write($"volume restore failed: {ex.GetType().Name} hr=0x{ex.HResult:X8}"); } return 0; }
            try { _o.Rescan(true); _o.RaiseChanged(); } catch { }
            return 0;
        }
    }

    private sealed class Events : IAudioSessionEvents
    {
        private readonly AppVolume _o;
        public Events(AppVolume o) => _o = o;
        public int OnDisplayNameChanged(string newDisplayName, ref Guid ctx) => 0;
        public int OnIconPathChanged(string newIconPath, ref Guid ctx) => 0;
        public int OnSimpleVolumeChanged(float newVolume, bool newMute, ref Guid ctx)
        {
            bool ours = ctx == OurCtx;
            _o.RaiseChanged();
            if (!ours) _o.RaiseExternal();
            return 0;
        }
        public int OnChannelVolumeChanged(uint count, IntPtr volumes, uint changed, ref Guid ctx) => 0;
        public int OnGroupingParamChanged(ref Guid newGrouping, ref Guid ctx) => 0;
        public int OnStateChanged(int newState) => 0;
        public int OnSessionDisconnected(int reason) => 0;
    }

    /// <summary>Таблица процессов: родитель и exe нужны, чтобы свести звук дочернего процесса браузера к корню цепочки.</summary>
    internal sealed class ProcessTable
    {
        private readonly Dictionary<int, (int Parent, string Exe)> _map = new();

        public static ProcessTable Snapshot()
        {
            var t = new ProcessTable();
            var snap = CreateToolhelp32Snapshot(0x2 /* TH32CS_SNAPPROCESS */, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return t;
            try
            {
                var e = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
                for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                    t._map[(int)e.th32ProcessID] = ((int)e.th32ParentProcessID, e.szExeFile ?? "");
            }
            finally { CloseHandle(snap); }
            return t;
        }

        /// <summary>
        /// То же, что Snapshot().Describe(pid), но без снимка всех процессов: только сам процесс и цепочка родителей (до 16 шагов) — для редких событий.
        /// Не удалось открыть процесс — пустое имя exe (такой процесс под AUMID не подойдёт).
        /// </summary>
        public static AudioProc DescribeOne(int pid)
        {
            string exe = ExeOf(pid);
            int root = pid; string rootExe = exe;
            for (int guard = 0; guard < 16; guard++)
            {
                int parent = ParentOf(root);
                if (parent <= 0 || parent == root) break;
                var pe = ExeOf(parent);
                if (pe.Length == 0 || !string.Equals(pe, rootExe, StringComparison.OrdinalIgnoreCase)) break;
                root = parent; rootExe = pe;
            }
            return new AudioProc(pid, exe, root, rootExe, PackageFamilyOf(pid));
        }

        private static string ExeOf(int pid)
        {
            var h = OpenProcess(0x1000, false, (uint)pid);
            if (h == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(1024); uint n = (uint)sb.Capacity;
                if (!QueryFullProcessImageNameW(h, 0, sb, ref n)) return "";
                var full = sb.ToString(0, (int)n);
                int i = full.LastIndexOf('\\');
                return i >= 0 ? full[(i + 1)..] : full;
            }
            finally { CloseHandle(h); }
        }

        private static int ParentOf(int pid)
        {
            var h = OpenProcess(0x1000, false, (uint)pid);
            if (h == IntPtr.Zero) return 0;
            try
            {
                var pbi = new PROCESS_BASIC_INFORMATION();
                return NtQueryInformationProcess(h, 0, ref pbi, Marshal.SizeOf<PROCESS_BASIC_INFORMATION>(), out _) == 0 ? (int)pbi.InheritedFromUniqueProcessId : 0;
            }
            finally { CloseHandle(h); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_BASIC_INFORMATION
        {
            public IntPtr ExitStatus, PebBaseAddress, AffinityMask, BasePriority, UniqueProcessId, InheritedFromUniqueProcessId;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref uint size);
        [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(IntPtr h, int cls, ref PROCESS_BASIC_INFORMATION info, int len, out int retLen);

        public AudioProc Describe(int pid)
        {
            string exe = _map.TryGetValue(pid, out var me) ? me.Exe : "";
            // Корень цепочки: идём к родителю, пока родитель жив и имеет тот же exe (chrome.exe → chrome.exe → ...)
            int root = pid; string rootExe = exe;
            for (int guard = 0; guard < 16 && _map.TryGetValue(root, out var cur); guard++)
            {
                if (!_map.TryGetValue(cur.Parent, out var par) || cur.Parent == root) break;
                if (!string.Equals(par.Exe, cur.Exe, StringComparison.OrdinalIgnoreCase)) break;
                root = cur.Parent; rootExe = par.Exe;
            }
            return new AudioProc(pid, exe, root, rootExe, PackageFamilyOf(pid));
        }

        private static string? PackageFamilyOf(int pid)
        {
            var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                uint len = 0;
                GetPackageFamilyName(h, ref len, null); // 15700 = APPMODEL_ERROR_NO_PACKAGE; ERROR_INSUFFICIENT_BUFFER (122) — есть пакет
                if (len == 0) return null;
                var sb = new StringBuilder((int)len);
                return GetPackageFamilyName(h, ref len, sb) == 0 ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize, cntUsage, th32ProcessID;
            public UIntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32W e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32W e);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetPackageFamilyName(IntPtr process, ref uint len, StringBuilder? name);
    }


    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr groupingParam, uint flags, out IAudioSessionControl ctl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr groupingParam, uint flags, out ISimpleAudioVolume vol);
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

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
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
