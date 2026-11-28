using System.Net.WebSockets;
using Stellaria.Helper.Hosting;
using Stellaria.Helper.Server;
using Stellaria.Helper.Tests.TestSupport;

namespace Stellaria.Helper.Tests.Server;

public sealed class ClientSessionTests
{
    private static ClientSession Session(TemporaryDirectory directory, Log log) =>
        new(WebSocket.CreateFromStream(new MemoryStream(), new WebSocketCreationOptions { IsServer = true }), _ => null, new RequestRouter(log), log, _ => { }, TimeProvider.System, CancellationToken.None);

    [Fact]
    public async Task Sending_to_a_closed_session_is_ignored()
    {
        using var directory = new TemporaryDirectory();
        using var log = new Log(directory.Path, LogLevel.Info);
        var session = Session(directory, log);
        for (var index = 0; index < ClientSession.OutboundCapacity; index++)
        {
            session.Enqueue("reply");
        }

        await session.DisposeAsync();

        session.Enqueue("ping");
        session.EnqueueLatest("state:tasks", "tasks");
    }

    [Fact]
    public async Task Only_the_latest_value_of_a_key_waits_for_a_slow_reader()
    {
        using var directory = new TemporaryDirectory();
        using var log = new Log(directory.Path, LogLevel.Info);
        var session = Session(directory, log);

        for (var index = 0; index < 5000; index++)
        {
            session.EnqueueLatest("event:visualiser", $"frame {index}");
            session.EnqueueLatest("state:tasks", $"tasks {index}");
        }

        Assert.Equal(2, session.PendingLatest);
        await session.DisposeAsync();
    }
}
