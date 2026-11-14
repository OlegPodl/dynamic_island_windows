using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using DynamicIsland.Core;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace DynamicIsland.Services;

public sealed record AudioOutput(string Id, string Name, bool IsDefault)
{
    public string Glyph => AudioOutputService.GlyphFor(Name);
}

/// <summary>Аудиовыходы: список, текущий по умолчанию и переключение. Без опроса, только события Windows.</summary>
public sealed class AudioOutputService : IDisposable
{
    private readonly Dispatcher _dispatcher;

    /// <summary>Текущий выход по умолчанию (в UI-потоке).</summary>
    public AudioOutput? Current { get; private set; }

    public event Action<AudioOutput?>? Changed;

    public AudioOutputService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        MediaDevice.DefaultAudioRenderDeviceChanged += OnDefaultChanged;
        _ = RefreshCurrentAsync();
    }

    private void OnDefaultChanged(object sender, DefaultAudioRenderDeviceChangedEventArgs e)
    {
        if (e.Role == AudioDeviceRole.Default)
            _dispatcher.BeginInvoke(new Action(() => _ = RefreshCurrentAsync()));
    }

    private async Task RefreshCurrentAsync()
    {
        try
        {
            var id = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);
            AudioOutput? current = null;
            if (!string.IsNullOrEmpty(id))
            {
                var info = await DeviceInformation.CreateFromIdAsync(id);
                current = new AudioOutput(id, info.Name, true);
            }
            Current = current;
            Changed?.Invoke(current);
        }
        catch (Exception ex)
        {
            Log.Write($"audio: current failed: {ex.Message}");
        }
    }

    public async Task<IReadOnlyList<AudioOutput>> GetOutputsAsync()
    {
        try
        {
            var defaultId = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);
            var all = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector());
            return all
                .Where(d => d.IsEnabled)
                .Select(d => new AudioOutput(d.Id, d.Name, string.Equals(d.Id, defaultId, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name)
                .ToList();
        }
        catch (Exception ex)
        {
            Log.Write($"audio: list failed: {ex.Message}");
            return Array.Empty<AudioOutput>();
        }
    }

    /// <summary>Делает выход устройством по умолчанию для всех ролей (как выбор в панели звука Windows).</summary>
    public void SetDefault(AudioOutput output)
    {
        var endpointId = ToEndpointId(output.Id);
        try
        {
            var policy = (IPolicyConfig)new CPolicyConfigClient();
            try
            {
                for (int role = 0; role < 3; role++) // console, multimedia, communications
                    Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(endpointId, role));
            }
            finally
            {
                Marshal.ReleaseComObject(policy);
            }
            Log.Write($"audio: default -> {output.Name}");
        }
        catch (Exception ex)
        {
            Log.Write($"audio: switch to '{output.Name}' failed: {ex.Message}");
        }
    }

    /// <summary>"\\?\SWD#MMDEVAPI#{0.0.0.00000000}.{guid}#{класс}" → "{0.0.0.00000000}.{guid}".</summary>
    private static string ToEndpointId(string deviceId)
    {
        const string marker = "MMDEVAPI#";
        int start = deviceId.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return deviceId;
        start += marker.Length;
        int end = deviceId.IndexOf('#', start);
        return end < 0 ? deviceId[start..] : deviceId[start..end];
    }

    public static string GlyphFor(string name)
    {
        var n = name.ToLowerInvariant();
        string[] headphones = { "наушник", "headphone", "headset", "гарнитур", "buds", "airpods", "hands-free", "головн", "earphone" };
        string[] screens = { "hdmi", "displayport", "монитор", "monitor", "display", "nvidia", "tv", "тв" };
        if (headphones.Any(n.Contains)) return "\uE7F6";
        if (screens.Any(n.Contains)) return "\uE7F4";
        return "\uE7F5";
    }

    public void Dispose() => MediaDevice.DefaultAudioRenderDeviceChanged -= OnDefaultChanged;

    // Недокументированный, но стабильный с Windows 7 интерфейс, которым пользуется сама панель звука
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class CPolicyConfigClient { }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(IntPtr a, IntPtr b);
        [PreserveSig] int GetDeviceFormat(IntPtr a, int b, IntPtr c);
        [PreserveSig] int ResetDeviceFormat(IntPtr a);
        [PreserveSig] int SetDeviceFormat(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int GetProcessingPeriod(IntPtr a, int b, IntPtr c, IntPtr d);
        [PreserveSig] int SetProcessingPeriod(IntPtr a, IntPtr b);
        [PreserveSig] int GetShareMode(IntPtr a, IntPtr b);
        [PreserveSig] int SetShareMode(IntPtr a, IntPtr b);
        [PreserveSig] int GetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int SetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int visible);
    }
}
