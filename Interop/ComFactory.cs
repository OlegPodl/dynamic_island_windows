using System;

namespace DynamicIsland.Interop;

/// <summary>
/// Общее создание COM-объектов Core Audio. Раньше в трёх файлах (AppVolume, EndpointVolume, CaptureSources) было по своему
/// [ComImport]-классу MMDeviceEnumerator с одним CLSID: когда в процессе первым создан один из них, .NET привязывает RCW
/// именно к этому типу, и `new` второго класса отдаёт обёртку чужого типа → InvalidCastException «MMDeviceEnumerator to MMDeviceEnumerator»
/// (у пилюли привязка громкости приложения и часть индикаторов молча не работали). Теперь объект создаётся без ComImport-класса
/// и приводится к интерфейсу того, кто его просит.
/// </summary>
internal static class ComFactory
{
    internal static readonly Guid MMDeviceEnumeratorClsid = new("BCDE0395-E52F-467C-8E3D-C4579291692E");

    /// <summary>Перечислитель устройств Windows (MMDeviceEnumerator). Привести к своему интерфейсу IMMDeviceEnumerator.</summary>
    internal static object CreateDeviceEnumerator() =>
        Activator.CreateInstance(Type.GetTypeFromCLSID(MMDeviceEnumeratorClsid, throwOnError: true)!)
        ?? throw new InvalidOperationException("MMDeviceEnumerator не создан");
}
