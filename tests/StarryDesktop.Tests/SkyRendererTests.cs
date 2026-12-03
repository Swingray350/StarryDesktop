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
}
