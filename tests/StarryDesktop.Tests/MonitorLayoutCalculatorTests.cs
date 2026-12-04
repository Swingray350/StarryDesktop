#nullable enable

using StarryDesktop.Core.Astronomy;

namespace StarryDesktop.Tests;

/// <summary>
/// マルチモニター配置におけるパノラマ視界割り当て計算の単体テストです。
/// </summary>
public sealed class MonitorLayoutCalculatorTests
{
    [Fact]
    public void BuildViewPlans_SingleMonitor_MatchesBaseAzimuthAndAltitude()
    {
        var monitors = new[]
        {
            new MonitorDescriptor("M1", 0, 0, 1920, 1080)
        };

        IReadOnlyList<MonitorViewPlan> plans = MonitorLayoutCalculator.BuildViewPlans(
            monitors,
            baseAzimuthDeg: 180.0,
            baseAltitudeDeg: 38.0,
            fieldOfViewDeg: 90.0,
            enablePanorama: true);

        Assert.Single(plans);
        Assert.InRange(plans[0].ViewAzimuthDeg, 179.99, 180.01);
        Assert.InRange(plans[0].ViewAltitudeDeg, 37.99, 38.01);
    }

    [Fact]
    public void BuildViewPlans_DualHorizontalPanorama_SplitsEastAndWestSymmetrically()
    {
        var monitors = new[]
        {
            new MonitorDescriptor("Right", 1920, 0, 1920, 1080),
            new MonitorDescriptor("Left", 0, 0, 1920, 1080)
        };

        IReadOnlyList<MonitorViewPlan> plans = MonitorLayoutCalculator.BuildViewPlans(
            monitors,
            baseAzimuthDeg: 180.0,
            baseAltitudeDeg: 38.0,
            fieldOfViewDeg: 90.0,
            enablePanorama: true);

        Assert.Equal(2, plans.Count);
        Assert.Equal("Left", plans[0].Monitor.MonitorId);
        Assert.Equal("Right", plans[1].Monitor.MonitorId);

        // 南向き(180°)では左モニターが東寄り(<180°)、右モニターが西寄り(>180°)になる
        Assert.True(plans[0].ViewAzimuthDeg < 180.0);
        Assert.True(plans[1].ViewAzimuthDeg > 180.0);
        double avgAz = (plans[0].ViewAzimuthDeg + plans[1].ViewAzimuthDeg) * 0.5;
        Assert.InRange(avgAz, 179.99, 180.01);
    }

    [Fact]
    public void BuildViewPlans_TripleHorizontalPanorama_KeepsCenterAtBaseAzimuth()
    {
        var monitors = new[]
        {
            new MonitorDescriptor("Left", -1920, 0, 1920, 1080),
            new MonitorDescriptor("Center", 0, 0, 1920, 1080),
            new MonitorDescriptor("Right", 1920, 0, 1920, 1080)
        };

        IReadOnlyList<MonitorViewPlan> plans = MonitorLayoutCalculator.BuildViewPlans(
            monitors,
            baseAzimuthDeg: 180.0,
            baseAltitudeDeg: 40.0,
            fieldOfViewDeg: 90.0,
            enablePanorama: true);

        Assert.Equal(3, plans.Count);
        Assert.Equal("Center", plans[1].Monitor.MonitorId);
        Assert.InRange(plans[1].ViewAzimuthDeg, 179.99, 180.01);
        Assert.True(plans[0].ViewAzimuthDeg < plans[1].ViewAzimuthDeg);
        Assert.True(plans[2].ViewAzimuthDeg > plans[1].ViewAzimuthDeg);
    }

    [Fact]
    public void BuildViewPlans_PanoramaDisabled_AssignsIdenticalDirectionToAllMonitors()
    {
        var monitors = new[]
        {
            new MonitorDescriptor("Left", 0, 0, 1920, 1080),
            new MonitorDescriptor("Right", 1920, 0, 2560, 1440)
        };

        IReadOnlyList<MonitorViewPlan> plans = MonitorLayoutCalculator.BuildViewPlans(
            monitors,
            baseAzimuthDeg: 120.0,
            baseAltitudeDeg: 42.0,
            fieldOfViewDeg: 90.0,
            enablePanorama: false);

        Assert.Equal(2, plans.Count);
        Assert.All(plans, p =>
        {
            Assert.InRange(p.ViewAzimuthDeg, 119.99, 120.01);
            Assert.InRange(p.ViewAltitudeDeg, 41.99, 42.01);
        });
    }

    [Fact]
    public void BuildViewPlans_WrappingAroundNorth_NormalizesAzimuthInto0To360Range()
    {
        var monitors = new[]
        {
            new MonitorDescriptor("Left", 0, 0, 1920, 1080),
            new MonitorDescriptor("Right", 1920, 0, 1920, 1080)
        };

        IReadOnlyList<MonitorViewPlan> plans = MonitorLayoutCalculator.BuildViewPlans(
            monitors,
            baseAzimuthDeg: 0.0,
            baseAltitudeDeg: 35.0,
            fieldOfViewDeg: 90.0,
            enablePanorama: true);

        Assert.All(plans, p => Assert.InRange(p.ViewAzimuthDeg, 0.0, 360.0));
        // 北(0°)基準なので左モニターは北西(300〜359°)、右モニターは北東(1〜60°)になる
        Assert.True(plans[0].ViewAzimuthDeg > 300.0);
        Assert.True(plans[1].ViewAzimuthDeg < 60.0);
    }
}
