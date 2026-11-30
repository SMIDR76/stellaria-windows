using Stellaria.Helper.Desktop;

namespace Stellaria.Helper.Tests.Desktop;

public sealed class ZebarSentinelTests
{
    private const int AccessViolation = unchecked((int)0xC0000005);

    private static readonly DateTimeOffset s_start = new(2026, 11, 30, 12, 20, 56, TimeSpan.Zero);

    private static DateTimeOffset At(double seconds) => s_start + TimeSpan.FromSeconds(seconds);

    [Fact]
    public void A_crash_is_restarted()
    {
        Assert.True(ZebarSentinel.ShouldRestart(AccessViolation, At(55), DateTimeOffset.MinValue, []));
    }

    [Fact]
    public void A_normal_exit_is_left_alone()
    {
        Assert.False(ZebarSentinel.ShouldRestart(0, At(55), DateTimeOffset.MinValue, []));
    }

    [Fact]
    public void An_exit_caused_by_the_watchdog_is_left_to_the_watchdog()
    {
        Assert.False(ZebarSentinel.ShouldRestart(1, At(55), At(50), []));
        Assert.True(ZebarSentinel.ShouldRestart(1, At(80), At(50), []));
    }

    [Fact]
    public void Repeated_crashes_stop_being_restarted()
    {
        var restarts = new List<DateTimeOffset> { At(0), At(60), At(120) };

        Assert.False(ZebarSentinel.ShouldRestart(AccessViolation, At(180), DateTimeOffset.MinValue, restarts));
        Assert.True(ZebarSentinel.ShouldRestart(AccessViolation, At(0) + ZebarSentinel.BurstWindow + TimeSpan.FromSeconds(1), DateTimeOffset.MinValue, restarts));
    }

    [Fact]
    public void Zebar_is_started_once_when_it_never_appeared_after_logon()
    {
        Assert.False(ZebarSentinel.ShouldStartFirst(false, At(30), s_start));
        Assert.True(ZebarSentinel.ShouldStartFirst(false, At(60), s_start));
        Assert.False(ZebarSentinel.ShouldStartFirst(true, At(600), s_start));
    }
}
