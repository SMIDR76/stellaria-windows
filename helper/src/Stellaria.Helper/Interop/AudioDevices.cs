using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Stellaria.Helper.Interop;

[GeneratedComInterface]
[Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
internal partial interface IMMDeviceCollection
{
    [PreserveSig]
    int GetCount(out uint count);

    [PreserveSig]
    int Item(uint index, out IMMDevice device);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey
{
    public Guid FormatId;
    public uint PropertyId;
}

[GeneratedComInterface]
[Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
internal partial interface IPropertyStore
{
    [PreserveSig]
    int GetCount(out uint count);

    [PreserveSig]
    int GetAt(uint index, out PropertyKey key);

    [PreserveSig]
    int GetValue(in PropertyKey key, nint value);
}

[GeneratedComInterface]
[Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
internal partial interface IAudioEndpointVolume
{
    [PreserveSig]
    int RegisterControlChangeNotify(nint notify);

    [PreserveSig]
    int UnregisterControlChangeNotify(nint notify);

    [PreserveSig]
    int GetChannelCount(out uint count);

    [PreserveSig]
    int SetMasterVolumeLevel(float levelDb, in Guid eventContext);

    [PreserveSig]
    int SetMasterVolumeLevelScalar(float level, in Guid eventContext);

    [PreserveSig]
    int GetMasterVolumeLevel(out float levelDb);

    [PreserveSig]
    int GetMasterVolumeLevelScalar(out float level);

    [PreserveSig]
    int SetChannelVolumeLevel(uint channel, float levelDb, in Guid eventContext);

    [PreserveSig]
    int SetChannelVolumeLevelScalar(uint channel, float level, in Guid eventContext);

    [PreserveSig]
    int GetChannelVolumeLevel(uint channel, out float levelDb);

    [PreserveSig]
    int GetChannelVolumeLevelScalar(uint channel, out float level);

    [PreserveSig]
    int SetMute(int mute, in Guid eventContext);

    [PreserveSig]
    int GetMute(out int mute);
}

internal enum AudioFlow
{
    Playback = 0,
    Recording = 1,
}

internal sealed record AudioDevice(string Id, string Name, AudioFlow Flow, int Volume, bool Muted);

internal sealed record AudioSnapshot(IReadOnlyList<AudioDevice> Devices, string? DefaultPlayback, string? DefaultRecording);

internal sealed unsafe partial class AudioMixer
{
    public static readonly TimeSpan ListInterval = TimeSpan.FromSeconds(3);

    private const uint ClassContextAll = 0x17;
    private const uint StorageRead = 0;
    private const ushort VariantText = 31;
    private const int VariantSize = 24;
    private const int RoleConsole = 0;

    private static readonly Guid s_endpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    private static readonly PropertyKey s_friendlyName = new() { FormatId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), PropertyId = 14 };

    private readonly Dictionary<string, IAudioEndpointVolume> _volumes = new(StringComparer.Ordinal);
    private List<(string Id, string Name, AudioFlow Flow)> _devices = [];
    private DateTimeOffset _listedAt = DateTimeOffset.MinValue;
    private IMMDeviceEnumerator? _enumerator;

    public AudioSnapshot Read(DateTimeOffset now)
    {
        _enumerator ??= AudioEndpoints.Enumerator();
        var playback = DefaultId(_enumerator, AudioFlow.Playback);
        var recording = DefaultId(_enumerator, AudioFlow.Recording);
        if (now - _listedAt >= ListInterval || !Listed(playback) || !Listed(recording))
        {
            _devices = List(_enumerator);
            _listedAt = now;
            foreach (var stale in _volumes.Keys.Where(id => _devices.All(device => device.Id != id)).ToList())
            {
                _volumes.Remove(stale);
            }
        }

        var devices = new List<AudioDevice>(_devices.Count);
        foreach (var (id, name, flow) in _devices)
        {
            if (Volume(id) is not { } volume || volume.GetMasterVolumeLevelScalar(out var level) != 0 || volume.GetMute(out var muted) != 0)
            {
                continue;
            }

            devices.Add(new AudioDevice(id, name, flow, (int)Math.Round(Math.Clamp(level, 0f, 1f) * 100), muted != 0));
        }

        return new AudioSnapshot(devices, playback, recording);
    }

    public bool SetVolume(string? id, AudioFlow flow, int volume) =>
        Target(id, flow) is { } endpoint && endpoint.SetMasterVolumeLevelScalar(Math.Clamp(volume, 0, 100) / 100f, Guid.Empty) == 0;

    public bool SetMute(string? id, AudioFlow flow, bool muted) =>
        Target(id, flow) is { } endpoint && endpoint.SetMute(muted ? 1 : 0, Guid.Empty) == 0;

    public void Reset()
    {
        _volumes.Clear();
        _devices = [];
        _listedAt = DateTimeOffset.MinValue;
        _enumerator = null;
    }

    private bool Listed(string? id) => id is null || _devices.Any(device => device.Id == id);

    private IAudioEndpointVolume? Target(string? id, AudioFlow flow)
    {
        _enumerator ??= AudioEndpoints.Enumerator();
        var target = id ?? DefaultId(_enumerator, flow);
        return target is null ? null : Volume(target);
    }

    private IAudioEndpointVolume? Volume(string id)
    {
        if (_volumes.TryGetValue(id, out var cached))
        {
            return cached;
        }

        _enumerator ??= AudioEndpoints.Enumerator();
        if (_enumerator.GetDevice(id, out var device) != 0 || device is null || device.Activate(s_endpointVolume, ClassContextAll, 0, out var pointer) != 0 || pointer == 0)
        {
            return null;
        }

        try
        {
            var volume = ComInterfaceMarshaller<IAudioEndpointVolume>.ConvertToManaged((void*)pointer);
            if (volume is not null)
            {
                _volumes[id] = volume;
            }

            return volume;
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    private static string? DefaultId(IMMDeviceEnumerator enumerator, AudioFlow flow)
    {
        if (enumerator.GetDefaultAudioEndpoint((int)flow, RoleConsole, out var device) != 0 || device is null)
        {
            return null;
        }

        return Text(device.GetId(out var pointer), pointer);
    }

    private static List<(string Id, string Name, AudioFlow Flow)> List(IMMDeviceEnumerator enumerator)
    {
        var devices = new List<(string, string, AudioFlow)>();
        foreach (var flow in new[] { AudioFlow.Playback, AudioFlow.Recording })
        {
            if (enumerator.EnumAudioEndpoints((int)flow, AudioEndpoints.DeviceStateActive, out var collection) != 0 || collection is null || collection.GetCount(out var count) != 0)
            {
                continue;
            }

            for (uint index = 0; index < count; index++)
            {
                if (collection.Item(index, out var device) != 0 || device is null || Text(device.GetId(out var pointer), pointer) is not { } id)
                {
                    continue;
                }

                devices.Add((id, FriendlyName(device) ?? id, flow));
            }
        }

        return devices;
    }

    private static string? FriendlyName(IMMDevice device)
    {
        if (device.OpenPropertyStore(StorageRead, out var store) != 0 || store is null)
        {
            return null;
        }

        var variant = stackalloc byte[VariantSize];
        new Span<byte>(variant, VariantSize).Clear();
        if (store.GetValue(s_friendlyName, (nint)variant) != 0)
        {
            return null;
        }

        try
        {
            var text = *(ushort*)variant == VariantText ? *(nint*)(variant + 8) : 0;
            return text == 0 ? null : Marshal.PtrToStringUni(text);
        }
        finally
        {
            _ = PropVariantClear((nint)variant);
        }
    }

    private static string? Text(int result, nint pointer)
    {
        if (result != 0 || pointer == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(pointer);
        }
        finally
        {
            Marshal.FreeCoTaskMem(pointer);
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int PropVariantClear(nint value);
}
