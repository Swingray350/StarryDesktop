#nullable enable

using StarryDesktop.Core.Astronomy;

namespace StarryDesktop.Tests;

/// <summary>
/// 天文座標変換・恒星時計算・透視投影カメラの単体テストです。
/// </summary>
public sealed class AstroCalculatorTests
{
    [Fact]
    public void CalculateGreenwichMeanSiderealTimeDeg_AtJ2000Epoch_MatchesStandardValue()
    {
        var j2000 = new DateTimeOffset(2000, 1, 1, 12, 0, 0, TimeSpan.Zero);

        double gmst = AstroCalculator.CalculateGreenwichMeanSiderealTimeDeg(j2000);

        Assert.InRange(gmst, 280.46, 280.47);
    }

    [Fact]
    public void CalculateLocalSiderealTimeDeg_AdvancesApproximately15DegPerSolarHour()
    {
        var t0 = new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);
        var t1 = t0.AddHours(1);

        double lst0 = AstroCalculator.CalculateLocalSiderealTimeDeg(t0, 139.77);
        double lst1 = AstroCalculator.CalculateLocalSiderealTimeDeg(t1, 139.77);
        double diff = AstroCalculator.NormalizeDegrees(lst1 - lst0);

        // 1太陽時は約 15.04107 度の恒星時に相当する
        Assert.InRange(diff, 15.03, 15.05);
    }

    [Fact]
    public void EquatorialToHorizontal_NorthCelestialPole_MatchesObserverLatitudeAndNorthAzimuth()
    {
        double latTokyo = 35.68;
        HorizontalCoordinate coord = AstroCalculator.EquatorialToHorizontal(
            raDeg: 45.0,
            decDeg: 90.0,
            latitudeDeg: latTokyo,
            localSiderealTimeDeg: 120.0);

        Assert.InRange(coord.AltitudeDeg, latTokyo - 0.01, latTokyo + 0.01);
        Assert.True(coord.AzimuthDeg < 0.01 || coord.AzimuthDeg > 359.99);
    }

    [Fact]
    public void EquatorialToHorizontal_CelestialEquatorOnMeridian_IsDueSouthAtExpectedAltitude()
    {
        double latTokyo = 35.68;
        double lst = 100.0;

        // 時角0（赤経 == 地方恒星時）かつ赤緯0度の天体は真南（方位180度）、高度 90 - 緯度 に南中する
        HorizontalCoordinate coord = AstroCalculator.EquatorialToHorizontal(
            raDeg: lst,
            decDeg: 0.0,
            latitudeDeg: latTokyo,
            localSiderealTimeDeg: lst);

        Assert.InRange(coord.AzimuthDeg, 179.99, 180.01);
        Assert.InRange(coord.AltitudeDeg, (90.0 - latTokyo) - 0.01, (90.0 - latTokyo) + 0.01);
    }

    [Fact]
    public void SkyCamera_Project_CenterTargetMapsToImageCenter_AndBehindReturnsNull()
    {
        var camera = new SkyCamera(
            viewAzimuthDeg: 180.0,
            viewAltitudeDeg: 38.0,
            fieldOfViewDeg: 90.0,
            width: 1920,
            height: 1080);

        ProjectedPoint? center = camera.Project(new HorizontalCoordinate(180.0, 38.0));
        ProjectedPoint? behind = camera.Project(new HorizontalCoordinate(0.0, 10.0));

        Assert.NotNull(center);
        Assert.InRange(center.Value.X, 959.5f, 960.5f);
        Assert.InRange(center.Value.Y, 539.5f, 540.5f);
        Assert.Null(behind);

        double unprojectedAlt = camera.UnprojectAltitudeDeg(960f, 540f);
        Assert.InRange(unprojectedAlt, 37.99, 38.01);
    }
}
