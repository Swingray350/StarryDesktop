#nullable enable

namespace StarryDesktop.Core.Models;

/// <summary>
/// 観測地を素早く設定するための都市プリセットを表します。
/// </summary>
/// <param name="Name">UIに表示する都市名。</param>
/// <param name="LatitudeDeg">緯度（度、北緯が正）。</param>
/// <param name="LongitudeDeg">経度（度、東経が正）。</param>
public sealed record CityPreset(string Name, double LatitudeDeg, double LongitudeDeg);

/// <summary>
/// 主要都市の観測地プリセット一覧を提供します。
/// </summary>
public static class CityPresets
{
    /// <summary>
    /// 日本国内および海外主要都市のプリセット一覧です。
    /// </summary>
    public static IReadOnlyList<CityPreset> All { get; } =
    [
        new("東京", 35.68, 139.77),
        new("札幌", 43.06, 141.35),
        new("仙台", 38.27, 140.87),
        new("名古屋", 35.18, 136.91),
        new("大阪", 34.69, 135.50),
        new("広島", 34.39, 132.46),
        new("福岡", 33.59, 130.40),
        new("那覇", 26.21, 127.68),
        new("ロンドン", 51.51, -0.13),
        new("ニューヨーク", 40.71, -74.01),
        new("シドニー", -33.87, 151.21)
    ];
}
