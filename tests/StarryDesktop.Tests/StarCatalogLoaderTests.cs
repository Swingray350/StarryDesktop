#nullable enable

using StarryDesktop.Core.Data;
using StarryDesktop.Core.Models;
using StarryDesktop.Core.Settings;

namespace StarryDesktop.Tests;

/// <summary>
/// 埋め込み恒星・星座カタログおよび設定ストアの単体テストです。
/// </summary>
public sealed class StarCatalogLoaderTests
{
    [Fact]
    public void LoadDefault_LoadsStarsAndConstellationsWithValidRanges()
    {
        StarCatalog catalog = StarCatalogLoader.LoadDefault();

        Assert.True(catalog.Stars.Count > 4000, $"Expected > 4000 stars, got {catalog.Stars.Count}");

        // 全天で最も明るい恒星シリウス（約 -1.44 等級）が含まれていることを確認する
        Assert.Contains(catalog.Stars, s => s.Magnitude < -1.0);

        foreach (StarRecord star in catalog.Stars)
        {
            Assert.InRange(star.RightAscensionDeg, 0.0, 360.0);
            Assert.InRange(star.DeclinationDeg, -90.0, 90.0);
        }

        // 88星座分の特徴量が存在し、有名星座と非有名星座の両方が識別されていることを確認する
        Assert.True(catalog.Constellations.Count >= 88);
        Assert.Contains(catalog.Constellations, c => c.IsFamous && c.Id == "Ori" && c.JapaneseName == "オリオン座");
        Assert.Contains(catalog.Constellations, c => !c.IsFamous);
        Assert.All(catalog.Constellations, c =>
        {
            Assert.NotEmpty(c.Segments);
            Assert.False(string.IsNullOrWhiteSpace(c.JapaneseName));
            Assert.InRange(c.LabelRaDeg, 0.0, 360.0);
            Assert.InRange(c.LabelDecDeg, -90.0, 90.0);
        });
    }

    [Fact]
    public void OpenMilkyWayTextureStream_ReturnsNonEmptyStream()
    {
        using Stream stream = StarCatalogLoader.OpenMilkyWayTextureStream();
        Assert.True(stream.Length > 10000);
    }

    [Fact]
    public void SettingsStore_RoundTripAndCorruptedFileFallback_WorksSafely()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"StarryDesktopTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            string path = Path.Combine(tempDir, "settings.json");
            var store = new SettingsStore(path);

            // ファイルが存在しない場合はデフォルト値が返る
            AppSettings initial = store.Load();
            Assert.True(initial.ShowConstellationLines);
            Assert.Equal(15, initial.UpdateIntervalMinutes);

            initial.ShowConstellationLines = false;
            initial.LatitudeDeg = 43.06;
            initial.LongitudeDeg = 141.35;
            initial.UpdateIntervalMinutes = 30;
            store.Save(initial);

            AppSettings reloaded = store.Load();
            Assert.False(reloaded.ShowConstellationLines);
            Assert.InRange(reloaded.LatitudeDeg, 43.05, 43.07);
            Assert.InRange(reloaded.LongitudeDeg, 141.34, 141.36);
            Assert.Equal(30, reloaded.UpdateIntervalMinutes);

            // JSONが破損していても例外を出さず既定値へフォールバックする
            File.WriteAllText(path, "{ broken json !!!");
            AppSettings fallback = store.Load();
            Assert.True(fallback.ShowConstellationLines);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
