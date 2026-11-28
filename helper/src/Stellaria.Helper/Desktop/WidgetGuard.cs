namespace Stellaria.Helper.Desktop;

internal readonly record struct WidgetCensus(int Widgets, int Bars, int ConnectionsLastMinute);

internal sealed class WidgetGuard
{
    public static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(150);
    public static readonly TimeSpan NoWidgetLimit = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan NoBarLimit = TimeSpan.FromSeconds(45);
    public const int StormLimit = 150;

    private DateTimeOffset? _noWidgetSince;
    private DateTimeOffset? _noBarSince;
    private DateTimeOffset _quietUntil = DateTimeOffset.MinValue;

    public void Pause(DateTimeOffset until)
    {
        if (until > _quietUntil)
        {
            _quietUntil = until;
        }

        _noWidgetSince = null;
        _noBarSince = null;
    }

    public string? Check(DateTimeOffset now, DateTimeOffset? zebarStartedAt, WidgetCensus census)
    {
        if (zebarStartedAt is not { } started || now - started < StartupGrace || now < _quietUntil)
        {
            _noWidgetSince = null;
            _noBarSince = null;
            return null;
        }

        _noWidgetSince = census.Widgets == 0 ? _noWidgetSince ?? now : null;
        _noBarSince = census.Widgets > 0 && census.Bars == 0 ? _noBarSince ?? now : null;
        if (_noWidgetSince is { } lost && now - lost >= NoWidgetLimit)
        {
            return $"No widget has been connected for {NoWidgetLimit.TotalSeconds:F0} seconds";
        }

        if (_noBarSince is { } missing && now - missing >= NoBarLimit)
        {
            return $"The bar has not been connected for {NoBarLimit.TotalSeconds:F0} seconds";
        }

        if (census.ConnectionsLastMinute >= StormLimit)
        {
            return $"Widgets reconnected {census.ConnectionsLastMinute} times in a minute";
        }

        return null;
    }
}
