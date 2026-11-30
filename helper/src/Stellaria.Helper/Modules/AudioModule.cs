using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Stellaria.Helper.Desktop;
using Stellaria.Helper.Interop;
using Stellaria.Helper.Protocol;
using Stellaria.Helper.Server;

namespace Stellaria.Helper.Modules;

internal sealed class AudioModule : IHelperModule
{
    public const int MaxEndpointIdLength = 256;
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    private readonly AudioMixer _mixer = new();
    private string _published = "";
    private int _polling;
    private bool _failing;
    private Timer? _poll;

    public string Name => "audio";

    public static JsonObject ToJson(AudioSnapshot snapshot)
    {
        JsonObject Describe(AudioDevice device) => new()
        {
            ["deviceId"] = device.Id,
            ["name"] = device.Name,
            ["type"] = device.Flow == AudioFlow.Playback ? "playback" : "recording",
            ["volume"] = device.Volume,
            ["isMuted"] = device.Muted,
            ["isDefaultPlayback"] = device.Flow == AudioFlow.Playback && device.Id == snapshot.DefaultPlayback,
            ["isDefaultRecording"] = device.Flow == AudioFlow.Recording && device.Id == snapshot.DefaultRecording,
        };

        var playback = new JsonArray();
        var recording = new JsonArray();
        var all = new JsonArray();
        JsonObject? defaultPlayback = null;
        JsonObject? defaultRecording = null;
        foreach (var device in snapshot.Devices)
        {
            (device.Flow == AudioFlow.Playback ? playback : recording).Add((JsonNode)Describe(device));
            all.Add((JsonNode)Describe(device));
            if (device.Flow == AudioFlow.Playback && device.Id == snapshot.DefaultPlayback)
            {
                defaultPlayback = Describe(device);
            }
            else if (device.Flow == AudioFlow.Recording && device.Id == snapshot.DefaultRecording)
            {
                defaultRecording = Describe(device);
            }
        }

        return new JsonObject
        {
            ["defaultPlaybackDevice"] = defaultPlayback,
            ["defaultRecordingDevice"] = defaultRecording,
            ["playbackDevices"] = playback,
            ["recordingDevices"] = recording,
            ["allDevices"] = all,
        };
    }

    public Task StartAsync(ModuleContext context)
    {
        _poll = new Timer(_ => Poll(context), null, TimeSpan.Zero, PollInterval);
        context.Shutdown.Register(() => _poll.Dispose());
        context.Router.Register("audio.setVolume", async (request, _) =>
        {
            var volume = request.RequireInteger("volume", 0, 100);
            var (id, flow) = Target(request);
            await ChangeDeviceAsync(context, () => _mixer.SetVolume(id, flow, volume)).ConfigureAwait(false);
            return null;
        });
        context.Router.Register("audio.setMute", async (request, _) =>
        {
            var muted = request.RequireBoolean("muted");
            var (id, flow) = Target(request);
            await ChangeDeviceAsync(context, () => _mixer.SetMute(id, flow, muted)).ConfigureAwait(false);
            return null;
        });
        context.Router.Register("audio.setDefault", async (request, _) =>
        {
            var id = request.RequireString("id");
            if (id.Length > MaxEndpointIdLength)
            {
                throw new HelperException(ErrorCode.InvalidParams, "Audio device id is too long.");
            }

            await context.Loop.InvokeAsync(() =>
            {
                if (!AudioEndpoints.IsActiveEndpoint(id))
                {
                    throw new HelperException(ErrorCode.NotFound, "This audio device is not connected.");
                }

                var result = AudioEndpoints.SetDefault(id);
                if (result != 0)
                {
                    throw new HelperException(ErrorCode.Failed, $"Windows refused the audio device (0x{result:X8}).");
                }
            }).ConfigureAwait(false);
            return null;
        });
        context.Router.Register("audio.sessions", async (_, _) =>
        {
            var sessions = await context.Loop.InvokeAsync(AudioSessions.List).ConfigureAwait(false);
            var list = new JsonArray();
            foreach (var session in sessions)
            {
                var process = context.Desktop.Processes.Find(session.ProcessId);
                var name = session.IsSystemSounds ? "system" : SessionName(session, process);
                var icon = process is null ? null : await context.Icons.GetAsync(process.ImagePath).ConfigureAwait(false);
                list.Add((JsonNode)new JsonObject
                {
                    ["id"] = session.Id,
                    ["name"] = name,
                    ["system"] = session.IsSystemSounds,
                    ["volume"] = (int)Math.Round(session.Volume * 100),
                    ["muted"] = session.Muted,
                    ["icon"] = icon,
                });
            }

            return list;
        });
        context.Router.Register("audio.setSessionVolume", async (request, _) =>
        {
            var id = RequireSessionId(request);
            var volume = request.RequireInteger("volume", 0, 100);
            await ChangeSessionAsync(context, () => AudioSessions.SetVolume(id, volume / 100f)).ConfigureAwait(false);
            return null;
        });
        context.Router.Register("audio.setSessionMute", async (request, _) =>
        {
            var id = RequireSessionId(request);
            var muted = request.RequireBoolean("muted");
            await ChangeSessionAsync(context, () => AudioSessions.SetMute(id, muted)).ConfigureAwait(false);
            return null;
        });
        return Task.CompletedTask;
    }

    public const int MaxSessionIdLength = 1024;

    public static string SessionName(AudioSession session, ProcessIdentity? process)
    {
        if (session.DisplayName.Length > 0 && !session.DisplayName.StartsWith('@'))
        {
            return session.DisplayName;
        }

        return process?.Name ?? $"PID {session.ProcessId}";
    }

    private static string RequireSessionId(RequestContext request)
    {
        var id = request.RequireString("id");
        return id.Length <= MaxSessionIdLength ? id : throw new HelperException(ErrorCode.InvalidParams, "Audio session id is too long.");
    }

    private static (string? Id, AudioFlow Flow) Target(RequestContext request)
    {
        if (!request.Params.ContainsKey("id"))
        {
            return (null, AudioFlow.Playback);
        }

        var id = request.RequireString("id");
        return id.Length <= MaxEndpointIdLength ? (id, AudioFlow.Playback) : throw new HelperException(ErrorCode.InvalidParams, "Audio device id is too long.");
    }

    private async Task ChangeDeviceAsync(ModuleContext context, Func<bool> change)
    {
        var changed = await context.Loop.InvokeAsync(() =>
        {
            try
            {
                return change();
            }
            catch (Exception exception) when (exception is COMException or InvalidCastException)
            {
                _mixer.Reset();
                return false;
            }
        }).ConfigureAwait(false);
        if (!changed)
        {
            throw new HelperException(ErrorCode.NotFound, "This audio device is not available.");
        }

        Poll(context);
    }

    private void Poll(ModuleContext context)
    {
        if (Interlocked.Exchange(ref _polling, 1) == 1)
        {
            return;
        }

        context.Loop.Post(() =>
        {
            try
            {
                var data = ToJson(_mixer.Read(context.Time.GetUtcNow()));
                var text = data.ToJsonString();
                if (_failing)
                {
                    _failing = false;
                    context.Log.Info("audio", "Audio devices can be read again.");
                }

                if (text != _published)
                {
                    _published = text;
                    context.Hub.Publish("audio", data);
                }
            }
            catch (Exception exception) when (exception is COMException or InvalidCastException)
            {
                _mixer.Reset();
                if (!_failing)
                {
                    _failing = true;
                    context.Log.Warning("audio", "Audio devices could not be read; retrying.", exception);
                }
            }
            finally
            {
                Volatile.Write(ref _polling, 0);
            }
        });
    }

    private static async Task ChangeSessionAsync(ModuleContext context, Func<bool> change)
    {
        if (!await context.Loop.InvokeAsync(change).ConfigureAwait(false))
        {
            throw new HelperException(ErrorCode.NotFound, "This audio session has ended.");
        }
    }
}
