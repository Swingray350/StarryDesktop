#nullable enable

using SkiaSharp;
using StarryDesktop.Core.Astronomy;
using StarryDesktop.Core.Data;
using StarryDesktop.Core.Models;
using StarryDesktop.Core.Settings;
using StarryDesktop.Rendering;

namespace StarryDesktop.Tests;

/// <summary>
/// 星空レンダラーのPNG生成・星座線ON/OFF切替・昼間の夜空描画に関する単体テストです。
/// </summary>
public sealed class SkyRendererTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Fact]
    public void Render_ProducesValidPng_AndConstellationToggleChangesOutput()
    {
        StarCatalog catalog = StarCatalogLoader.LoadDefault();
        var renderer = new SkyRenderer();

        // 冬の夜（東京 21:00 JST = 12:00 UTC、南の空＝オリオン座周辺が見える時刻）
        var winterNightUtc = new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

        var settingsOn = new AppSettings
        {
            ShowConstellationLines = true,
            FamousConstellationsOnly = true
        };
        var settingsOff = new AppSettings
        {
            ShowConstellationLines = false,
            FamousConstellationsOnly = true
        };

        SkyRenderResult resultOn = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(settingsOn, 640, 360, winterNightUtc));
        SkyRenderResult resultOff = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(settingsOff, 640, 360, winterNightUtc));

        Assert.True(resultOn.PngBytes.Length > 1000);
        Assert.Equal(PngSignature, resultOn.PngBytes[..8]);
        Assert.True(resultOn.VisibleStarsCount > 100);
        Assert.True(resultOn.DrawnConstellationSegmentsCount > 0);

        Assert.Equal(PngSignature, resultOff.PngBytes[..8]);
        Assert.Equal(0, resultOff.DrawnConstellationSegmentsCount);
        Assert.False(resultOn.PngBytes.AsSpan().SequenceEqual(resultOff.PngBytes));
    }

    [Fact]
    public void Render_AtSolarNoon_StillRendersDarkNightSkyWithoutDaylight()
    {
        StarCatalog catalog = StarCatalogLoader.LoadDefault();
        var renderer = new SkyRenderer();

        // 東京の正午（12:00 JST = 03:00 UTC）でも、太陽を無視して暗い夜空として星を描く
        var tokyoNoonUtc = new DateTimeOffset(2026, 6, 15, 3, 0, 0, TimeSpan.Zero);
        var options = SkyRenderOptions.FromSettings(new AppSettings(), 320, 180, tokyoNoonUtc);

        SkyRenderResult result = renderer.Render(catalog, options);
        using SKBitmap bitmap = SKBitmap.Decode(result.PngBytes);

        Assert.NotNull(bitmap);

        // 上空中央付近の平均輝度が暗い夜空の範囲に収まっていることを確認する
        long totalBrightness = 0;
        int samples = 0;
        for (int y = 10; y < 60; y += 5)
        {
            for (int x = 80; x < 240; x += 10)
            {
                SKColor c = bitmap.GetPixel(x, y);
                totalBrightness += c.Red + c.Green + c.Blue;
                samples++;
            }
        }

        double avgChannelSum = (double)totalBrightness / samples;
        Assert.True(avgChannelSum < 90.0, $"Expected dark sky even at noon, got avg RGB sum {avgChannelSum:F1}");
        Assert.True(result.VisibleStarsCount > 50);
    }

    [Fact]
    public void Render_ConstellationNamesAndMilkyWayToggles_AffectRenderedOutput()
    {
        StarCatalog catalog = StarCatalogLoader.LoadDefault();
        var renderer = new SkyRenderer();

        // 夏の夜（東京 21:00 JST = 12:00 UTC、さそり座・いて座・はくちょう座の天の川が映る時刻）
        var summerNightUtc = new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.Zero);

        var fullOn = new AppSettings
        {
            ShowConstellationLines = true,
            ShowConstellationNames = true,
            FamousConstellationsOnly = true,
            ShowMilkyWay = true
        };
        var namesOff = fullOn.Clone();
        namesOff.ShowConstellationNames = false;

        var milkyOff = fullOn.Clone();
        milkyOff.ShowMilkyWay = false;

        SkyRenderResult resFull = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(fullOn, 640, 360, summerNightUtc));
        SkyRenderResult resNamesOff = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(namesOff, 640, 360, summerNightUtc));
        SkyRenderResult resMilkyOff = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(milkyOff, 640, 360, summerNightUtc));

        Assert.True(resFull.DrawnConstellationNamesCount > 0);
        Assert.Equal(0, resNamesOff.DrawnConstellationNamesCount);
        Assert.False(resFull.PngBytes.AsSpan().SequenceEqual(resNamesOff.PngBytes));
        Assert.False(resFull.PngBytes.AsSpan().SequenceEqual(resMilkyOff.PngBytes));
    }

    [Fact]
    public void Render_MoonAndPlanetsAndLinkedPlanetNames_BehaveAsConfigured()
    {
        StarCatalog catalog = StarCatalogLoader.LoadDefault();
        var renderer = new SkyRenderer();

        // 2026年1月3日 12:30 UTC (21:30 JST 東京・東〜南東の空): 満月と木星が見える時刻
        var fullMoonNightUtc = new DateTimeOffset(2026, 1, 3, 12, 30, 0, TimeSpan.Zero);

        var allOn = new AppSettings
        {
            ViewAzimuthDeg = 105.0,
            ViewAltitudeDeg = 48.0,
            ShowConstellationLines = true,
            ShowConstellationNames = true,
            ShowMoon = true,
            ShowPlanets = true
        };

        var moonOff = allOn.Clone();
        moonOff.ShowMoon = false;

        var planetsOff = allOn.Clone();
        planetsOff.ShowPlanets = false;

        var namesOff = allOn.Clone();
        namesOff.ShowConstellationNames = false;

        SkyRenderResult resAllOn = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(allOn, 640, 360, fullMoonNightUtc));
        SkyRenderResult resMoonOff = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(moonOff, 640, 360, fullMoonNightUtc));
        SkyRenderResult resPlanetsOff = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(planetsOff, 640, 360, fullMoonNightUtc));
        SkyRenderResult resNamesOff = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(namesOff, 640, 360, fullMoonNightUtc));

        Assert.True(resAllOn.MoonDrawn);
        Assert.False(resMoonOff.MoonDrawn);
        Assert.False(resAllOn.PngBytes.AsSpan().SequenceEqual(resMoonOff.PngBytes));

        Assert.True(resAllOn.DrawnPlanetsCount > 0);
        Assert.Equal(0, resPlanetsOff.DrawnPlanetsCount);
        Assert.False(resAllOn.PngBytes.AsSpan().SequenceEqual(resPlanetsOff.PngBytes));

        // 星座名ON時は惑星名も表示され、OFF時は星座名・惑星名のどちらも表示されない
        Assert.True(resAllOn.DrawnPlanetNamesCount > 0);
        Assert.Equal(0, resNamesOff.DrawnConstellationNamesCount);
        Assert.Equal(0, resNamesOff.DrawnPlanetNamesCount);
    }

    [Fact]
    public void Render_QuarterMoon_ShadowSideBlendsIntoSkyBackground()
    {
        StarCatalog catalog = StarCatalogLoader.LoadDefault();
        var renderer = new SkyRenderer();

        // 2026年1月26日 05:00 UTC（輝面比 約50%の半月、東京東空 高度約40°）
        var quarterMoonUtc = new DateTimeOffset(2026, 1, 26, 5, 0, 0, TimeSpan.Zero);
        const double lat = 35.68;
        const double lon = 139.77;
        const int width = 1280;
        const int height = 720;
        const double fovDeg = 90.0;

        double lstDeg = AstroCalculator.CalculateLocalSiderealTimeDeg(quarterMoonUtc, lon);
        MoonState moon = SolarSystemCalculator.CalculateMoon(quarterMoonUtc);
        HorizontalCoordinate geoMoon = AstroCalculator.EquatorialToHorizontal(
            moon.RightAscensionDeg,
            moon.DeclinationDeg,
            lat,
            lstDeg);
        HorizontalCoordinate topoMoon = SolarSystemCalculator.ApplyLunarParallax(geoMoon, moon.DistanceKm);

        var settingsWithMoon = new AppSettings
        {
            LatitudeDeg = lat,
            LongitudeDeg = lon,
            ViewAzimuthDeg = topoMoon.AzimuthDeg,
            ViewAltitudeDeg = topoMoon.AltitudeDeg,
            FieldOfViewDeg = fovDeg,
            ShowConstellationLines = false,
            ShowConstellationNames = false,
            ShowMilkyWay = false,
            ShowPlanets = false,
            ShowMoon = true
        };
        AppSettings settingsWithoutMoon = settingsWithMoon.Clone();
        settingsWithoutMoon.ShowMoon = false;

        SkyRenderResult withMoonRes = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(settingsWithMoon, width, height, quarterMoonUtc));
        SkyRenderResult withoutMoonRes = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(settingsWithoutMoon, width, height, quarterMoonUtc));

        Assert.True(withMoonRes.MoonDrawn);
        Assert.False(withoutMoonRes.MoonDrawn);

        using SKBitmap moonBmp = SKBitmap.Decode(withMoonRes.PngBytes);
        using SKBitmap bgBmp = SKBitmap.Decode(withoutMoonRes.PngBytes);

        var camera = new SkyCamera(topoMoon.AzimuthDeg, topoMoon.AltitudeDeg, fovDeg, width, height);
        ProjectedPoint? center = camera.Project(topoMoon);
        Assert.NotNull(center);

        HorizontalCoordinate sunHoriz = AstroCalculator.EquatorialToHorizontal(
            moon.SunRightAscensionDeg,
            moon.SunDeclinationDeg,
            lat,
            lstDeg);
        double sunAngleRad = camera.ProjectTangentDirectionAngleRad(topoMoon, sunHoriz);

        float scale = Math.Clamp(Math.Min(width, height) / 1080f, 0.45f, 2.5f);
        float moonRadiusPx = 13.5f * scale;
        float cosSun = MathF.Cos((float)sunAngleRad);
        float sinSun = MathF.Sin((float)sunAngleRad);

        // 1. 半月の影側境界（0.85r 内側 vs 1.15r 外側）で不自然な円盤輪郭の段差が出ないことを確認する
        int innerEdgeX = (int)MathF.Round(center.Value.X - cosSun * moonRadiusPx * 0.85f);
        int innerEdgeY = (int)MathF.Round(center.Value.Y - sinSun * moonRadiusPx * 0.85f);
        int outerEdgeX = (int)MathF.Round(center.Value.X - cosSun * moonRadiusPx * 1.15f);
        int outerEdgeY = (int)MathF.Round(center.Value.Y - sinSun * moonRadiusPx * 1.15f);

        SKColor innerShadow = moonBmp.GetPixel(innerEdgeX, innerEdgeY);
        SKColor outerSky = moonBmp.GetPixel(outerEdgeX, outerEdgeY);
        Assert.InRange(Math.Abs(innerShadow.Red - outerSky.Red), 0, 6);
        Assert.InRange(Math.Abs(innerShadow.Green - outerSky.Green), 0, 6);
        Assert.InRange(Math.Abs(innerShadow.Blue - outerSky.Blue), 0, 6);

        // 2. 半月の影側（0.55r）でも月光ハロー分の控えめな増加のみに留まり、固定色の円盤が浮かないことを確認する
        int shadowX = (int)MathF.Round(center.Value.X - cosSun * moonRadiusPx * 0.55f);
        int shadowY = (int)MathF.Round(center.Value.Y - sinSun * moonRadiusPx * 0.55f);
        SKColor moonShadow = moonBmp.GetPixel(shadowX, shadowY);
        SKColor bgShadow = bgBmp.GetPixel(shadowX, shadowY);
        Assert.InRange(Math.Abs(moonShadow.Red - bgShadow.Red), 0, 32);
        Assert.InRange(Math.Abs(moonShadow.Green - bgShadow.Green), 0, 32);
        Assert.InRange(Math.Abs(moonShadow.Blue - bgShadow.Blue), 0, 32);

        // 3. 照らされた側（+0.55r）は背景より十分に明るく描画されていることを確認する
        int litX = (int)MathF.Round(center.Value.X + cosSun * moonRadiusPx * 0.55f);
        int litY = (int)MathF.Round(center.Value.Y + sinSun * moonRadiusPx * 0.55f);
        SKColor moonLit = moonBmp.GetPixel(litX, litY);
        SKColor bgLit = bgBmp.GetPixel(litX, litY);
        int litSum = moonLit.Red + moonLit.Green + moonLit.Blue;
        int bgLitSum = bgLit.Red + bgLit.Green + bgLit.Blue;
        Assert.True(litSum > bgLitSum + 180, $"Expected lit side ({litSum}) to be noticeably brighter than sky ({bgLitSum}).");
    }

    [Fact]
    public void Render_CrescentMoon_ShadowSideMatchesBackgroundSky()
    {
        StarCatalog catalog = StarCatalogLoader.LoadDefault();
        var renderer = new SkyRenderer();

        // 2026年1月22日 08:00 UTC（輝面比 約12.5%の三日月）
        var crescentMoonUtc = new DateTimeOffset(2026, 1, 22, 8, 0, 0, TimeSpan.Zero);
        const double lat = 35.68;
        const double lon = 139.77;
        const int width = 1280;
        const int height = 720;
        const double fovDeg = 90.0;

        double lstDeg = AstroCalculator.CalculateLocalSiderealTimeDeg(crescentMoonUtc, lon);
        MoonState moon = SolarSystemCalculator.CalculateMoon(crescentMoonUtc);
        HorizontalCoordinate geoMoon = AstroCalculator.EquatorialToHorizontal(
            moon.RightAscensionDeg,
            moon.DeclinationDeg,
            lat,
            lstDeg);
        HorizontalCoordinate topoMoon = SolarSystemCalculator.ApplyLunarParallax(geoMoon, moon.DistanceKm);

        var settingsWithMoon = new AppSettings
        {
            LatitudeDeg = lat,
            LongitudeDeg = lon,
            ViewAzimuthDeg = topoMoon.AzimuthDeg,
            ViewAltitudeDeg = topoMoon.AltitudeDeg,
            FieldOfViewDeg = fovDeg,
            ShowConstellationLines = false,
            ShowConstellationNames = false,
            ShowMilkyWay = false,
            ShowPlanets = false,
            ShowMoon = true
        };
        AppSettings settingsWithoutMoon = settingsWithMoon.Clone();
        settingsWithoutMoon.ShowMoon = false;

        SkyRenderResult withMoonRes = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(settingsWithMoon, width, height, crescentMoonUtc));
        SkyRenderResult withoutMoonRes = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(settingsWithoutMoon, width, height, crescentMoonUtc));

        using SKBitmap moonBmp = SKBitmap.Decode(withMoonRes.PngBytes);
        using SKBitmap bgBmp = SKBitmap.Decode(withoutMoonRes.PngBytes);

        var camera = new SkyCamera(topoMoon.AzimuthDeg, topoMoon.AltitudeDeg, fovDeg, width, height);
        ProjectedPoint? center = camera.Project(topoMoon);
        Assert.NotNull(center);

        HorizontalCoordinate sunHoriz = AstroCalculator.EquatorialToHorizontal(
            moon.SunRightAscensionDeg,
            moon.SunDeclinationDeg,
            lat,
            lstDeg);
        double sunAngleRad = camera.ProjectTangentDirectionAngleRad(topoMoon, sunHoriz);

        float scale = Math.Clamp(Math.Min(width, height) / 1080f, 0.45f, 2.5f);
        float sampleOffsetPx = 13.5f * scale * 0.45f;
        int shadowX = (int)MathF.Round(center.Value.X - MathF.Cos((float)sunAngleRad) * sampleOffsetPx);
        int shadowY = (int)MathF.Round(center.Value.Y - MathF.Sin((float)sunAngleRad) * sampleOffsetPx);

        SKColor moonShadow = moonBmp.GetPixel(shadowX, shadowY);
        SKColor bgShadow = bgBmp.GetPixel(shadowX, shadowY);

        Assert.InRange(Math.Abs(moonShadow.Red - bgShadow.Red), 0, 6);
        Assert.InRange(Math.Abs(moonShadow.Green - bgShadow.Green), 0, 6);
        Assert.InRange(Math.Abs(moonShadow.Blue - bgShadow.Blue), 0, 6);
    }

    [Fact]
    public void Render_BrightPlanet_UsesCompactNakedEyeHaloWithoutSpikes()
    {
        StarCatalog catalog = StarCatalogLoader.LoadDefault();
        var renderer = new SkyRenderer();

        // 2026年10月28日 02:00 UTC（金星 約-4.1等級、東京 高度約38°）
        var venusUtc = new DateTimeOffset(2026, 10, 28, 2, 0, 0, TimeSpan.Zero);
        const double lat = 35.68;
        const double lon = 139.77;
        const int width = 1920;
        const int height = 1080;
        const double fovDeg = 90.0;

        double lstDeg = AstroCalculator.CalculateLocalSiderealTimeDeg(venusUtc, lon);
        PlanetPosition venus = SolarSystemCalculator.CalculatePlanets(venusUtc).First(p => p.Id == "Venus");
        HorizontalCoordinate venusHoriz = AstroCalculator.EquatorialToHorizontal(
            venus.RightAscensionDeg,
            venus.DeclinationDeg,
            lat,
            lstDeg);

        var settingsWithPlanets = new AppSettings
        {
            LatitudeDeg = lat,
            LongitudeDeg = lon,
            ViewAzimuthDeg = venusHoriz.AzimuthDeg,
            ViewAltitudeDeg = venusHoriz.AltitudeDeg,
            FieldOfViewDeg = fovDeg,
            ShowConstellationLines = false,
            ShowConstellationNames = false,
            ShowMilkyWay = false,
            ShowMoon = false,
            ShowPlanets = true
        };
        AppSettings settingsWithoutPlanets = settingsWithPlanets.Clone();
        settingsWithoutPlanets.ShowPlanets = false;

        SkyRenderResult withPlanetsRes = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(settingsWithPlanets, width, height, venusUtc));
        SkyRenderResult withoutPlanetsRes = renderer.Render(
            catalog,
            SkyRenderOptions.FromSettings(settingsWithoutPlanets, width, height, venusUtc));

        using SKBitmap planetBmp = SKBitmap.Decode(withPlanetsRes.PngBytes);
        using SKBitmap bgBmp = SKBitmap.Decode(withoutPlanetsRes.PngBytes);

        var camera = new SkyCamera(venusHoriz.AzimuthDeg, venusHoriz.AltitudeDeg, fovDeg, width, height);
        ProjectedPoint? center = camera.Project(venusHoriz);
        Assert.NotNull(center);

        int cx = (int)MathF.Round(center.Value.X);
        int cy = (int)MathF.Round(center.Value.Y);

        // 金星中心部は背景より十分に明るく鋭く光っていることを確認する
        SKColor planetCenter = planetBmp.GetPixel(cx, cy);
        SKColor bgCenter = bgBmp.GetPixel(cx, cy);
        int centerSum = planetCenter.Red + planetCenter.Green + planetCenter.Blue;
        int bgCenterSum = bgCenter.Red + bgCenter.Green + bgCenter.Blue;
        Assert.True(centerSum > bgCenterSum + 200, $"Expected Venus center ({centerSum}) to be noticeably brighter than sky ({bgCenterSum}).");

        // 18px離れた位置は旧ハロー・十字光条の影響圏内だが、B案では完全に圏外となり背景と一致することを確認する
        SKColor planetOffset = planetBmp.GetPixel(cx + 18, cy);
        SKColor bgOffset = bgBmp.GetPixel(cx + 18, cy);
        Assert.InRange(Math.Abs(planetOffset.Red - bgOffset.Red), 0, 4);
        Assert.InRange(Math.Abs(planetOffset.Green - bgOffset.Green), 0, 4);
        Assert.InRange(Math.Abs(planetOffset.Blue - bgOffset.Blue), 0, 4);
    }
}
