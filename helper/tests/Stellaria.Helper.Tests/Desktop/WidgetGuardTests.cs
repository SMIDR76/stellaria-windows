using Stellaria.Helper.Desktop;

namespace Stellaria.Helper.Tests.Desktop;

public sealed class WidgetGuardTests
{
    private static readonly DateTimeOffset s_start = new(2026, 11, 28, 3, 0, 0, TimeSpan.Zero);
    private static readonly WidgetCensus s_healthy = new(27, 2, 0);

    private static DateTimeOffset At(double seconds) => s_start + TimeSpan.FromSeconds(seconds);

    [Fact]
    public void A_healthy_theme_is_left_alone()
    {
        var guard = new WidgetGuard();

        for (var second = 0; second < 600; second += 5)
        {
            Assert.Null(guard.Check(At(second), s_start, s_healthy));
        }
    }

    [Fact]
    public void Zebar_without_any_widget_is_restarted_after_the_grace_and_the_limit()
    {
        var guard = new WidgetGuard();
        var dead = new WidgetCensus(0, 0, 0);

        Assert.Null(guard.Check(At(60), s_start, dead));
        Assert.Null(guard.Check(At(150), s_start, dead));
        Assert.Null(guard.Check(At(175), s_start, dead));
        Assert.NotNull(guard.Check(At(180), s_start, dead));
    }

    [Fact]
    public void Widgets_without_a_bar_are_restarted_after_the_limit()
    {
        var guard = new WidgetGuard();
        var barless = new WidgetCensus(25, 0, 0);

        Assert.Null(guard.Check(At(200), s_start, barless));
        Assert.Null(guard.Check(At(240), s_start, barless));
        Assert.NotNull(guard.Check(At(245), s_start, barless));
    }

    [Fact]
    public void A_bar_coming_back_resets_the_count()
    {
        var guard = new WidgetGuard();

        Assert.Null(guard.Check(At(200), s_start, new WidgetCensus(25, 0, 0)));
        Assert.Null(guard.Check(At(230), s_start, s_healthy));
        Assert.Null(guard.Check(At(250), s_start, new WidgetCensus(25, 0, 0)));
        Assert.Null(guard.Check(At(290), s_start, new WidgetCensus(25, 0, 0)));
    }

    [Fact]
    public void A_reconnect_storm_is_stopped()
    {
        var guard = new WidgetGuard();

        Assert.Null(guard.Check(At(200), s_start, new WidgetCensus(27, 2, 120)));
        Assert.NotNull(guard.Check(At(205), s_start, new WidgetCensus(27, 2, 206)));
    }

    [Fact]
    public void Nothing_happens_while_zebar_is_stopped_or_after_a_resume()
    {
        var guard = new WidgetGuard();
        var dead = new WidgetCensus(0, 0, 0);

        Assert.Null(guard.Check(At(500), null, dead));
        guard.Pause(At(650));
        Assert.Null(guard.Check(At(600), s_start, dead));
        Assert.Null(guard.Check(At(660), s_start, dead));
        Assert.NotNull(guard.Check(At(690), s_start, dead));
    }
}
