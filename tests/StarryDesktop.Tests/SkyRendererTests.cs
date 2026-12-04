#nullable enable

using SkiaSharp;
using StarryDesktop.Core.Data;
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
}
