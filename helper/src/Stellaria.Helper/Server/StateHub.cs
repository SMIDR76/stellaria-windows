using System.Text.Json.Nodes;
using Stellaria.Helper.Protocol;
using Stellaria.Helper.Security;

namespace Stellaria.Helper.Server;

internal sealed class StateHub
{
    public static readonly TimeSpan ConnectionMemory = TimeSpan.FromMinutes(5);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _states = new(StringComparer.Ordinal);
    private readonly List<ClientSession> _sessions = [];
    private readonly Queue<DateTimeOffset> _connections = new();

    public int SessionCount
    {
        get
        {
            lock (_gate)
            {
                return _sessions.Count;
            }
        }
    }

    public IReadOnlyList<ClientSession> Sessions
    {
        get
        {
            lock (_gate)
            {
                return [.. _sessions];
            }
        }
    }

    public bool Publish(string topic, JsonNode? data)
    {
        var message = Messages.State(topic, data);
        ClientSession[] targets;
        lock (_gate)
        {
            if (_states.TryGetValue(topic, out var previous) && previous == message)
            {
                return false;
            }

            _states[topic] = message;
            targets = [.. _sessions];
        }

        var scope = TopicScope(topic);
        foreach (var session in targets)
        {
            if (session.Grant.Allows(scope))
            {
                session.EnqueueLatest(LatestKey(topic), message);
            }
        }

        return true;
    }

    public void Raise(string name, JsonNode? data)
    {
        var message = Messages.Event(name, data);
        var scope = Scopes.ForEvent(name) ?? Scopes.Config;
        foreach (var session in Sessions)
        {
            if (session.Grant.Allows(scope))
            {
                session.Enqueue(message);
            }
        }
    }

    public void Stream(string name, string widget, JsonNode? data)
    {
        var message = Messages.Event(name, data);
        var scope = Scopes.ForEvent(name) ?? Scopes.Config;
        foreach (var session in Sessions)
        {
            if (session.Widget == widget && session.Grant.Allows(scope))
            {
                session.EnqueueLatest($"event:{name}", message);
            }
        }
    }

    public int ConnectionsSince(DateTimeOffset since)
    {
        lock (_gate)
        {
            return _connections.Count(at => at >= since);
        }
    }

    private static string LatestKey(string topic) => $"state:{topic}";

    public void Broadcast(string message)
    {
        foreach (var session in Sessions)
        {
            session.Enqueue(message);
        }
    }

    private static string TopicScope(string topic) => Scopes.ForTopic(topic) ?? Scopes.Config;

    public void Attach(ClientSession session)
    {
        KeyValuePair<string, string>[] snapshot;
        lock (_gate)
        {
            _sessions.Add(session);
            var now = DateTimeOffset.UtcNow;
            _connections.Enqueue(now);
            while (_connections.Count > 0 && now - _connections.Peek() > ConnectionMemory)
            {
                _connections.Dequeue();
            }

            snapshot = [.. _states.Where(state => session.Grant.Allows(TopicScope(state.Key)))];
        }

        foreach (var (topic, message) in snapshot)
        {
            session.EnqueueLatest(LatestKey(topic), message);
        }
    }

    public void Detach(ClientSession session)
    {
        lock (_gate)
        {
            _sessions.Remove(session);
        }
    }

    public string? CurrentState(string topic)
    {
        lock (_gate)
        {
            return _states.GetValueOrDefault(topic);
        }
    }
}
