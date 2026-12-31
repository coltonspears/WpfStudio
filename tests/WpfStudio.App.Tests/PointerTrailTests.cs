using System.Windows;
using WpfStudio.App.Behaviors;

namespace WpfStudio.App.Tests;

public sealed class PointerTrailTests
{
    private static readonly Rect MenuOnTheRight = new(200, 100, 150, 300);

    [Theory]
    [InlineData("straight across", 100, 110, 120, 110, true)]
    [InlineData("down to its last entries, over those of its parent", 100, 110, 120, 150, true)]
    [InlineData("under it", 100, 110, 120, 180, false)]
    [InlineData("straight down", 100, 110, 100, 130, false)]
    [InlineData("away from it", 100, 110, 80, 110, false)]
    [InlineData("at rest", 100, 110, 100, 110, false)]
    [InlineData("already there", 150, 110, 210, 390, true)]
    public void LeadsToAsksWhetherTheLineMeetsTheMenu(string way, double fromX, double fromY, double toX, double toY, bool leads)
    {
        var trail = new PointerTrail(new StoppedClock());

        trail.Add(new Point(fromX, fromY));
        trail.Add(new Point(toX, toY));

        Assert.True(leads == trail.LeadsTo(MenuOnTheRight), way);
    }

    [Fact]
    public void LeadsToFollowsAPointerToAMenuOnTheLeft()
    {
        var trail = new PointerTrail(new StoppedClock());

        trail.Add(new Point(400, 110));
        trail.Add(new Point(380, 130));

        Assert.True(trail.LeadsTo(MenuOnTheRight));
    }

    [Fact]
    public void LeadsToForgetsAWayThatEndedAMomentAgo()
    {
        var clock = new StoppedClock();
        var trail = new PointerTrail(clock);
        trail.Add(new Point(100, 110));
        trail.Add(new Point(120, 110));

        clock.Now += TimeSpan.FromSeconds(1);
        trail.Add(new Point(120, 110));

        Assert.False(trail.LeadsTo(MenuOnTheRight));
    }

    [Fact]
    public void LeadsToCountsThePlaceThePointerSetOutFrom()
    {
        var clock = new StoppedClock();
        var trail = new PointerTrail(clock);
        trail.Add(new Point(100, 110));

        clock.Now += TimeSpan.FromSeconds(5);
        trail.Add(new Point(101, 111));

        Assert.True(trail.LeadsTo(MenuOnTheRight));
    }

    [Fact]
    public void LeadsToKnowsNothingWithoutAPointer() => Assert.False(new PointerTrail(new StoppedClock()).LeadsTo(MenuOnTheRight));

    private sealed class StoppedClock : TimeProvider
    {
        public TimeSpan Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }
}
