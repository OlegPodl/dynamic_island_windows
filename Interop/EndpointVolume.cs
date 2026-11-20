using System;
using System.Runtime.InteropServices;

namespace DynamicIsland.Interop;

/// <summary>
/// Громкость и «без звука» устройства по умолчанию через WASAPI IAudioEndpointVolume (TV-39).
/// Подписка на события: без опроса, системный экранный индикатор не трогаем (мы только слушаем).
/// Уведомления приходят из потока COM.
/// </summary>
internal sealed class EndpointVolume : IDisposable
{
    private IAudioEndpointVolume? _vol;
    private Callback? _cb;

    /// <summary>Громкость 0..1 и «без звука». Приходит не в UI-потоке.</summary>
    public event Action<float, bool>? Changed;

    /// <summary>Подписаться на устройство по умолчанию (render — вывод, иначе — микрофон). false — устройства нет.</summary>
    public bool Attach(bool render, out float volume, out bool muted)
    {
        Detach();
        volume = 0; muted = false;
        IMMDeviceEnumerator? en = null; IMMDevice? dev = null;
        try
        {
            en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            if (en.GetDefaultAudioEndpoint(render ? 0 : 1, 1 /* eMultimedia */, out dev) != 0 || dev == null) return false;
            var iid = typeof(IAudioEndpointVolume).GUID;
            if (dev.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var obj) != 0) return false;
            _vol = (IAudioEndpointVolume)obj;
            _vol.GetMasterVolumeLevelScalar(out volume);
            _vol.GetMute(out muted);
            _cb = new Callback(this);
            if (_vol.RegisterControlChangeNotify(_cb) != 0) { Detach(); return false; }
            return true;
        }
        catch { Detach(); return false; }
        finally
        {
            if (dev != null) Marshal.ReleaseComObject(dev);
            if (en != null) Marshal.ReleaseComObject(en);
        }
    }

    /// <summary>Переключить «без звука» (toggle от текущего). Вызывать в UI-потоке. null — устройства нет/ошибка COM.</summary>
    public bool? ToggleMute()
    {
        var v = _vol;
        if (v == null) return null;
        try
        {
            return ToggleCore(
                () => v.GetMute(out var m) == 0 ? m : null,
                m => { var ctx = Guid.Empty; return v.SetMute(m, ref ctx); });
        }
        catch { return null; }
    }

    /// <summary>Чистая логика toggle: прочитать текущее, записать обратное; null — чтение или запись не удались.</summary>
    internal static bool? ToggleCore(Func<bool?> get, Func<bool, int> set)
    {
        var cur = get();
        if (cur == null) return null;
        var next = !cur.Value;
        return set(next) == 0 ? next : null;
    }

    public void Detach()
    {
        try { if (_vol != null && _cb != null) _vol.UnregisterControlChangeNotify(_cb); } catch { }
        try { if (_vol != null) Marshal.ReleaseComObject(_vol); } catch { }
        _vol = null; _cb = null;
    }

    public void Dispose() => Detach();

    private sealed class Callback : IAudioEndpointVolumeCallback
    {
        private readonly EndpointVolume _owner;
        public Callback(EndpointVolume owner) => _owner = owner;

        public int OnNotify(IntPtr data)
        {
            try
            {
                // AUDIO_VOLUME_NOTIFICATION_DATA: GUID (16) | BOOL bMuted (4) | float fMasterVolume (4) | ...
                if (data == IntPtr.Zero) return 0;
                bool muted = Marshal.ReadInt32(data, 16) != 0;
                float vol = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, 20));
                _owner.Changed?.Invoke(vol, muted);
            }
            catch { /* из потока COM исключения наружу не пускаем */ }
            return 0;
        }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumerator { }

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

    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr notifyData);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
