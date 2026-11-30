using Stellaria.Helper.Interop;
using Stellaria.Helper.Modules;

namespace Stellaria.Helper.Tests.Modules;

public sealed class AudioDevicesTests
{
    private static readonly AudioDevice s_speakers = new("render-1", "Speakers", AudioFlow.Playback, 42, false);
    private static readonly AudioDevice s_headset = new("render-2", "Headset", AudioFlow.Playback, 80, true);
    private static readonly AudioDevice s_microphone = new("capture-1", "Microphone", AudioFlow.Recording, 65, false);

    [Fact]
    public void The_state_has_the_shape_the_widgets_read()
    {
        var json = AudioModule.ToJson(new AudioSnapshot([s_speakers, s_headset, s_microphone], "render-1", "capture-1"));

        Assert.Equal("render-1", json["defaultPlaybackDevice"]!["deviceId"]!.GetValue<string>());
        Assert.Equal(42, json["defaultPlaybackDevice"]!["volume"]!.GetValue<int>());
        Assert.Equal("Microphone", json["defaultRecordingDevice"]!["name"]!.GetValue<string>());
        Assert.Equal(2, json["playbackDevices"]!.AsArray().Count);
        Assert.Single(json["recordingDevices"]!.AsArray());
        Assert.Equal(3, json["allDevices"]!.AsArray().Count);
        Assert.True(json["playbackDevices"]![0]!["isDefaultPlayback"]!.GetValue<bool>());
        Assert.False(json["playbackDevices"]![1]!["isDefaultPlayback"]!.GetValue<bool>());
        Assert.True(json["playbackDevices"]![1]!["isMuted"]!.GetValue<bool>());
    }

    [Fact]
    public void No_default_device_is_a_null_device_not_a_crash()
    {
        var json = AudioModule.ToJson(new AudioSnapshot([], null, null));

        Assert.Null(json["defaultPlaybackDevice"]);
        Assert.Null(json["defaultRecordingDevice"]);
        Assert.Empty(json["playbackDevices"]!.AsArray());
    }

    [Fact]
    public void The_mixer_reads_the_devices_of_this_machine()
    {
        var mixer = new AudioMixer();

        var snapshot = mixer.Read(DateTimeOffset.UtcNow);
        Assert.SkipWhen(snapshot.DefaultPlayback is null, "This machine has no audio output.");

        var output = Assert.Single(snapshot.Devices, device => device.Id == snapshot.DefaultPlayback);
        Assert.Equal(AudioFlow.Playback, output.Flow);
        Assert.InRange(output.Volume, 0, 100);
        Assert.False(string.IsNullOrWhiteSpace(output.Name));
        Assert.Equal(snapshot.Devices.Count, mixer.Read(DateTimeOffset.UtcNow).Devices.Count);
    }
}
