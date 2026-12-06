#nullable enable

using StarryDesktop.Core.Astronomy;
using StarryDesktop.Core.Settings;
using StarryDesktop.Rendering;

namespace StarryDesktop.Tests;

/// <summary>
/// マルチモニター配置における共通仮想カメラ（オフアクシス投影）およびパノラマ視界プラン計算の単体テストです。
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
        Assert.Null(plans[0].FocalLengthPx);
        Assert.Null(plans[0].PrincipalX);
        Assert.Null(plans[0].PrincipalY);
        Assert.Null(plans[0].ReferenceShortEdgePx);
    }

    [Fact]
    public void BuildViewPlans_PanoramaDisabled_AssignsIdenticalIndependentCameras()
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
            Assert.Null(p.FocalLengthPx);
            Assert.Null(p.PrincipalX);
            Assert.Null(p.PrincipalY);
            Assert.Null(p.ReferenceShortEdgePx);
        });
    }

    [Fact]
    public void BuildViewPlans_DualHorizontalPanorama_SeamMatchesPixelPerfectlyAndNoOverlap()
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
        MonitorViewPlan left = plans[0];
        MonitorViewPlan right = plans[1];
        Assert.Equal("Left", left.Monitor.MonitorId);
        Assert.Equal("Right", right.Monitor.MonitorId);

        Assert.NotNull(left.FocalLengthPx);
        Assert.NotNull(left.PrincipalX);
        Assert.NotNull(left.PrincipalY);
        Assert.NotNull(right.FocalLengthPx);
        Assert.NotNull(right.PrincipalX);
        Assert.NotNull(right.PrincipalY);

        // 全モニターが同一のカメラ向き・焦点距離を共有する
        Assert.Equal(left.ViewAzimuthDeg, right.ViewAzimuthDeg, 9);
        Assert.Equal(left.ViewAltitudeDeg, right.ViewAltitudeDeg, 9);
        Assert.Equal(left.FocalLengthPx!.Value, right.FocalLengthPx!.Value, 9);

        SkyCamera leftCamera = CreateCamera(left);
        SkyCamera rightCamera = CreateCamera(right);

        // 左モニター右端 (1920, y) と右モニター左端 (0, y) が完全に同じ天球座標を指す
        foreach (float y in new[] { 0f, 540f, 1080f })
        {
            HorizontalCoordinate leftEdge = leftCamera.UnprojectHorizontal(1920f, y);
            HorizontalCoordinate rightEdge = rightCamera.UnprojectHorizontal(0f, y);
            Assert.InRange(Math.Abs(leftEdge.AzimuthDeg - rightEdge.AzimuthDeg), 0.0, 1e-6);
            Assert.InRange(Math.Abs(leftEdge.AltitudeDeg - rightEdge.AltitudeDeg), 0.0, 1e-6);
        }

        // 同じ天体が2画面で1920pxシフトして投影され、重複やズレが発生しない
        foreach (var star in new[]
        {
            new HorizontalCoordinate(180.0, 38.0),
            new HorizontalCoordinate(170.0, 45.0)
        })
        {
            ProjectedPoint? leftPt = leftCamera.Project(star);
            ProjectedPoint? rightPt = rightCamera.Project(star);
            Assert.NotNull(leftPt);
            Assert.NotNull(rightPt);
            Assert.InRange(Math.Abs((leftPt!.Value.X - rightPt!.Value.X) - 1920.0), 0.0, 1e-3);
            Assert.InRange(Math.Abs(leftPt.Value.Y - rightPt.Value.Y), 0.0, 1e-3);
        }

        // 南(180°)基準なので左モニター中心は東寄り(<180°)、右モニター中心は西寄り(>180°)かつ対称になる
        HorizontalCoordinate leftCenter = leftCamera.UnprojectHorizontal(960f, 540f);
        HorizontalCoordinate rightCenter = rightCamera.UnprojectHorizontal(960f, 540f);
        Assert.True(leftCenter.AzimuthDeg < 180.0);
        Assert.True(rightCenter.AzimuthDeg > 180.0);
        Assert.InRange((leftCenter.AzimuthDeg + rightCenter.AzimuthDeg) * 0.5, 179.99, 180.01);
    }

    [Fact]
    public void BuildViewPlans_TripleHorizontalPanorama_ClampsTotalFovAndKeepsSeamsContinuous()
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
        Assert.InRange(plans[1].PrincipalX!.Value, 959.99, 960.01);

        double focal = plans[1].FocalLengthPx!.Value;
        double totalHorizontalFovDeg = 2.0 * AstroCalculator.RadiansToDegrees(Math.Atan((5760.0 * 0.5) / focal));
        Assert.True(totalHorizontalFovDeg <= 135.01);

        SkyCamera leftCamera = CreateCamera(plans[0]);
        SkyCamera centerCamera = CreateCamera(plans[1]);
        SkyCamera rightCamera = CreateCamera(plans[2]);

        HorizontalCoordinate leftCenterSeamL = leftCamera.UnprojectHorizontal(1920f, 540f);
        HorizontalCoordinate leftCenterSeamR = centerCamera.UnprojectHorizontal(0f, 540f);
        Assert.InRange(Math.Abs(leftCenterSeamL.AzimuthDeg - leftCenterSeamR.AzimuthDeg), 0.0, 1e-6);
        Assert.InRange(Math.Abs(leftCenterSeamL.AltitudeDeg - leftCenterSeamR.AltitudeDeg), 0.0, 1e-6);

        HorizontalCoordinate centerRightSeamL = centerCamera.UnprojectHorizontal(1920f, 540f);
        HorizontalCoordinate centerRightSeamR = rightCamera.UnprojectHorizontal(0f, 540f);
        Assert.InRange(Math.Abs(centerRightSeamL.AzimuthDeg - centerRightSeamR.AzimuthDeg), 0.0, 1e-6);
        Assert.InRange(Math.Abs(centerRightSeamL.AltitudeDeg - centerRightSeamR.AltitudeDeg), 0.0, 1e-6);
    }

    [Fact]
    public void BuildViewPlans_OffsetDifferentResolutions_AlignsPhysicalCoordinatesAtSeam()
    {
        var monitors = new[]
        {
            new MonitorDescriptor("LeftFhd", 0, 360, 1920, 1080),
            new MonitorDescriptor("RightWqhd", 1920, 0, 2560, 1440)
        };

        IReadOnlyList<MonitorViewPlan> plans = MonitorLayoutCalculator.BuildViewPlans(
            monitors,
            baseAzimuthDeg: 180.0,
            baseAltitudeDeg: 38.0,
            fieldOfViewDeg: 90.0,
            enablePanorama: true);

        Assert.Equal(2, plans.Count);
        Assert.Equal(1080, plans[0].ReferenceShortEdgePx);
        Assert.Equal(1080, plans[1].ReferenceShortEdgePx);

        SkyCamera leftCamera = CreateCamera(plans[0]);
        SkyCamera rightCamera = CreateCamera(plans[1]);

        // 左モニター上端(y=0)は仮想デスクトップY=360、すなわち右モニター上のy=360と一致する
        foreach (float leftY in new[] { 0f, 540f, 1080f })
        {
            HorizontalCoordinate leftEdge = leftCamera.UnprojectHorizontal(1920f, leftY);
            HorizontalCoordinate rightEdge = rightCamera.UnprojectHorizontal(0f, leftY + 360f);
            Assert.InRange(Math.Abs(leftEdge.AzimuthDeg - rightEdge.AzimuthDeg), 0.0, 1e-6);
            Assert.InRange(Math.Abs(leftEdge.AltitudeDeg - rightEdge.AltitudeDeg), 0.0, 1e-6);
        }
    }

    [Fact]
    public void BuildViewPlans_WrappingAroundNorth_ProjectsWestOnLeftAndEastOnRight()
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

        SkyCamera leftCamera = CreateCamera(plans[0]);
        SkyCamera rightCamera = CreateCamera(plans[1]);

        HorizontalCoordinate leftCenter = leftCamera.UnprojectHorizontal(960f, 540f);
        HorizontalCoordinate rightCenter = rightCamera.UnprojectHorizontal(960f, 540f);

        Assert.InRange(leftCenter.AzimuthDeg, 300.0, 360.0);
        Assert.InRange(rightCenter.AzimuthDeg, 0.0, 60.0);
    }

    [Fact]
    public void BuildViewPlans_DifferentPhysicalSizesHorizontal_AlignsCenterAndMatchesPhysicalScale()
    {
        // 左: 14インチ FHD (300x169mm), 右: 27インチ FHD (600x338mm)
        var monitors = new[]
        {
            new MonitorDescriptor("Laptop14", 0, 0, 1920, 1080, PhysicalWidthMm: 300.0, PhysicalHeightMm: 169.0),
            new MonitorDescriptor("External27", 1920, 0, 1920, 1080, PhysicalWidthMm: 600.0, PhysicalHeightMm: 338.0)
        };

        IReadOnlyList<MonitorViewPlan> plans = MonitorLayoutCalculator.BuildViewPlans(
            monitors,
            baseAzimuthDeg: 180.0,
            baseAltitudeDeg: 38.0,
            fieldOfViewDeg: 90.0,
            MultiMonitorMode.Panorama);

        Assert.Equal(2, plans.Count);
        MonitorViewPlan left = plans[0];
        MonitorViewPlan right = plans[1];

        Assert.NotNull(left.RenderScaleOverride);
        Assert.NotNull(right.RenderScaleOverride);

        // ピクセル解像度は同じでも物理幅が1:2のため、焦点距離(px)および実寸描画倍率は左が右の約2倍になる
        double focalRatio = left.FocalLengthPx!.Value / right.FocalLengthPx!.Value;
        Assert.InRange(focalRatio, 1.98, 2.02);

        double scaleRatio = left.RenderScaleOverride!.Value / right.RenderScaleOverride!.Value;
        Assert.InRange(scaleRatio, 1.98, 2.02);

        SkyCamera leftCamera = CreateCamera(left);
        SkyCamera rightCamera = CreateCamera(right);

        // 垂直中央 (y=540) の境界で両モニターの視線方向が一致する
        HorizontalCoordinate leftCenterSeam = leftCamera.UnprojectHorizontal(1920f, 540f);
        HorizontalCoordinate rightCenterSeam = rightCamera.UnprojectHorizontal(0f, 540f);
        Assert.InRange(Math.Abs(leftCenterSeam.AzimuthDeg - rightCenterSeam.AzimuthDeg), 0.0, 1e-6);
        Assert.InRange(Math.Abs(leftCenterSeam.AltitudeDeg - rightCenterSeam.AltitudeDeg), 0.0, 1e-6);

        // 14インチの上端 (y=0) は27インチの画面高さの25%位置 (y=270) に一致する
        HorizontalCoordinate leftTopSeam = leftCamera.UnprojectHorizontal(1920f, 0f);
        HorizontalCoordinate rightQuarterSeam = rightCamera.UnprojectHorizontal(0f, 270f);
        Assert.InRange(Math.Abs(leftTopSeam.AzimuthDeg - rightQuarterSeam.AzimuthDeg), 0.0, 1e-2);
        Assert.InRange(Math.Abs(leftTopSeam.AltitudeDeg - rightQuarterSeam.AltitudeDeg), 0.0, 1e-2);
    }

    [Fact]
    public void BuildViewPlans_VerticalOffsetDifferentSizes_AlignsSeamContinuously()
    {
        // 上: 27インチ WQHD (600x338mm), 下: 14インチ FHD (300x169mm) を中央下に配置
        var monitors = new[]
        {
            new MonitorDescriptor("Top27", 0, 0, 2560, 1440, PhysicalWidthMm: 600.0, PhysicalHeightMm: 338.0),
            new MonitorDescriptor("Bottom14", 320, 1440, 1920, 1080, PhysicalWidthMm: 300.0, PhysicalHeightMm: 169.0)
        };

        IReadOnlyList<MonitorViewPlan> plans = MonitorLayoutCalculator.BuildViewPlans(
            monitors,
            baseAzimuthDeg: 180.0,
            baseAltitudeDeg: 40.0,
            fieldOfViewDeg: 90.0,
            MultiMonitorMode.Panorama);

        Assert.Equal(2, plans.Count);
        SkyCamera topCamera = CreateCamera(plans[0]);
        SkyCamera bottomCamera = CreateCamera(plans[1]);

        HorizontalCoordinate topBottomCenter = topCamera.UnprojectHorizontal(1280f, 1440f);
        HorizontalCoordinate bottomTopCenter = bottomCamera.UnprojectHorizontal(960f, 0f);
        Assert.InRange(Math.Abs(topBottomCenter.AzimuthDeg - bottomTopCenter.AzimuthDeg), 0.0, 1e-6);
        Assert.InRange(Math.Abs(topBottomCenter.AltitudeDeg - bottomTopCenter.AltitudeDeg), 0.0, 1e-6);
    }

    [Fact]
    public void BuildViewPlans_PerMonitorMode_AppliesCustomViewsAndFallbacksToBase()
    {
        var monitors = new[]
        {
            new MonitorDescriptor("M1", 0, 0, 1920, 1080),
            new MonitorDescriptor("M2", 1920, 0, 1920, 1080),
            new MonitorDescriptor("M3", 3840, 0, 1920, 1080)
        };

        var overrides = new Dictionary<string, (double AzimuthDeg, double AltitudeDeg)>(StringComparer.OrdinalIgnoreCase)
        {
            ["M1"] = (180.0, 35.0),
            ["m2"] = (0.0, 45.0)
        };

        IReadOnlyList<MonitorViewPlan> plans = MonitorLayoutCalculator.BuildViewPlans(
            monitors,
            baseAzimuthDeg: 90.0,
            baseAltitudeDeg: 50.0,
            fieldOfViewDeg: 90.0,
            MultiMonitorMode.PerMonitor,
            overrides);

        Assert.Equal(3, plans.Count);
        Assert.All(plans, p => Assert.Null(p.FocalLengthPx));

        Assert.InRange(plans[0].ViewAzimuthDeg, 179.99, 180.01);
        Assert.InRange(plans[0].ViewAltitudeDeg, 34.99, 35.01);

        Assert.InRange(plans[1].ViewAzimuthDeg, -0.01, 0.01);
        Assert.InRange(plans[1].ViewAltitudeDeg, 44.99, 45.01);

        // 未登録モニターは基準方角・仰角へフォールバックする
        Assert.InRange(plans[2].ViewAzimuthDeg, 89.99, 90.01);
        Assert.InRange(plans[2].ViewAltitudeDeg, 49.99, 50.01);
    }

    [Fact]
    public void AppSettings_BackwardCompatibilityAndClone_ResolvesAndCopiesCorrectly()
    {
        var legacySettings = new AppSettings
        {
            MultiMonitorMode = null,
            EnablePanoramaMultiMonitor = false,
            PerMonitorViews =
            [
                new MonitorViewOverride { MonitorId = "M1", ViewAzimuthDeg = 370.0, ViewAltitudeDeg = 95.0 },
                new MonitorViewOverride { MonitorId = "m1", ViewAzimuthDeg = 270.0, ViewAltitudeDeg = 25.0 },
                new MonitorViewOverride { MonitorId = "  ", ViewAzimuthDeg = 10.0, ViewAltitudeDeg = 20.0 }
            ]
        };

        legacySettings.Normalize();

        Assert.Equal(MultiMonitorMode.SameView, legacySettings.MultiMonitorMode);
        Assert.False(legacySettings.EnablePanoramaMultiMonitor);
        Assert.Single(legacySettings.PerMonitorViews);
        Assert.Equal(270.0, legacySettings.PerMonitorViews[0].ViewAzimuthDeg);
        Assert.Equal(25.0, legacySettings.PerMonitorViews[0].ViewAltitudeDeg);

        AppSettings cloned = legacySettings.Clone();
        cloned.PerMonitorViews[0].ViewAzimuthDeg = 45.0;
        Assert.Equal(270.0, legacySettings.PerMonitorViews[0].ViewAzimuthDeg);
    }

    [Fact]
    public void AppSettings_DefaultValues_MatchExpectedDefaults()
    {
        var settings = new AppSettings();
        settings.Normalize();

        // 観測地（東京）・基本設定・詳細設定の既定値が仕様通りであることを確認する
        Assert.Equal(35.68, settings.LatitudeDeg, 6);
        Assert.Equal(139.77, settings.LongitudeDeg, 6);
        Assert.Equal(180.0, settings.ViewAzimuthDeg, 6);
        Assert.Equal(50.0, settings.ViewAltitudeDeg, 6);
        Assert.Equal(120.0, settings.FieldOfViewDeg, 6);
        Assert.Equal(MultiMonitorMode.Panorama, settings.GetResolvedMultiMonitorMode());
        Assert.True(settings.EnablePanoramaMultiMonitor);
        Assert.True(settings.ShowConstellationLines);
        Assert.True(settings.ShowConstellationNames);
        Assert.True(settings.FamousConstellationsOnly);
        Assert.Equal(0.20, settings.ConstellationLineOpacity, 6);
        Assert.True(settings.ShowMilkyWay);
        Assert.Equal(0.50, settings.MilkyWayIntensity, 6);
        Assert.True(settings.ShowMoon);
        Assert.True(settings.ShowPlanets);
        Assert.Equal(1.0, settings.StarBrightness, 6);
        Assert.Equal(5, settings.UpdateIntervalMinutes);

        var monitorOverride = new MonitorViewOverride();
        Assert.Equal(50.0, monitorOverride.ViewAltitudeDeg, 6);

        var renderOptions = new SkyRenderOptions();
        Assert.Equal(35.68, renderOptions.LatitudeDeg, 6);
        Assert.Equal(139.77, renderOptions.LongitudeDeg, 6);
        Assert.Equal(180.0, renderOptions.ViewAzimuthDeg, 6);
        Assert.Equal(50.0, renderOptions.ViewAltitudeDeg, 6);
        Assert.Equal(120.0, renderOptions.FieldOfViewDeg, 6);
        Assert.True(renderOptions.ShowConstellationLines);
        Assert.True(renderOptions.ShowConstellationNames);
        Assert.True(renderOptions.FamousConstellationsOnly);
        Assert.Equal(0.20, renderOptions.ConstellationLineOpacity, 6);
        Assert.True(renderOptions.ShowMilkyWay);
        Assert.Equal(0.50, renderOptions.MilkyWayIntensity, 6);
        Assert.True(renderOptions.ShowMoon);
        Assert.True(renderOptions.ShowPlanets);
        Assert.Equal(1.0, renderOptions.StarBrightness, 6);
    }

    [Fact]
    public void AppSettings_Normalize_InvalidFloatingPointValues_FallBackToExpectedDefaults()
    {
        var invalidSettings = new AppSettings
        {
            LatitudeDeg = double.NaN,
            LongitudeDeg = double.PositiveInfinity,
            ViewAzimuthDeg = double.NaN,
            ViewAltitudeDeg = double.NegativeInfinity,
            FieldOfViewDeg = double.NaN,
            ConstellationLineOpacity = double.NaN,
            MilkyWayIntensity = double.PositiveInfinity,
            StarBrightness = double.NaN,
            UpdateIntervalMinutes = 0
        };

        invalidSettings.Normalize();

        Assert.Equal(35.68, invalidSettings.LatitudeDeg, 6);
        Assert.Equal(139.77, invalidSettings.LongitudeDeg, 6);
        Assert.Equal(180.0, invalidSettings.ViewAzimuthDeg, 6);
        Assert.Equal(50.0, invalidSettings.ViewAltitudeDeg, 6);
        Assert.Equal(120.0, invalidSettings.FieldOfViewDeg, 6);
        Assert.Equal(0.20, invalidSettings.ConstellationLineOpacity, 6);
        Assert.Equal(0.50, invalidSettings.MilkyWayIntensity, 6);
        Assert.Equal(1.0, invalidSettings.StarBrightness, 6);
        Assert.Equal(5, invalidSettings.UpdateIntervalMinutes);
    }

    [Fact]
    public void AppSettings_Normalize_ShortIntervals1And3Minutes_ArePreserved()
    {
        foreach (int validInterval in new[] { 1, 3, 5 })
        {
            var settings = new AppSettings { UpdateIntervalMinutes = validInterval };
            settings.Normalize();
            Assert.Equal(validInterval, settings.UpdateIntervalMinutes);
        }

        foreach (int nonPositive in new[] { 0, -5 })
        {
            var settings = new AppSettings { UpdateIntervalMinutes = nonPositive };
            settings.Normalize();
            Assert.Equal(5, settings.UpdateIntervalMinutes);
        }

        var overMax = new AppSettings { UpdateIntervalMinutes = 300 };
        overMax.Normalize();
        Assert.Equal(180, overMax.UpdateIntervalMinutes);
    }

    private static SkyCamera CreateCamera(MonitorViewPlan plan)
    {
        return new SkyCamera(
            plan.ViewAzimuthDeg,
            plan.ViewAltitudeDeg,
            plan.FocalLengthPx!.Value,
            plan.Monitor.Width,
            plan.Monitor.Height,
            plan.PrincipalX!.Value,
            plan.PrincipalY!.Value);
    }
}
