#nullable enable

using StarryDesktop.Core.Settings;

namespace StarryDesktop.Rendering;

/// <summary>
/// 星空レンダリング1回分の描画条件を保持します。
/// </summary>
public sealed record SkyRenderOptions
{
    /// <summary>
    /// 出力画像の幅（ピクセル）。
    /// </summary>
    public int Width { get; init; } = 1920;

    /// <summary>
    /// 出力画像の高さ（ピクセル）。
    /// </summary>
    public int Height { get; init; } = 1080;

    /// <summary>
    /// 観測地の緯度（度）。
    /// </summary>
    public double LatitudeDeg { get; init; } = 35.68;

    /// <summary>
    /// 観測地の経度（度）。
    /// </summary>
    public double LongitudeDeg { get; init; } = 139.77;

    /// <summary>
    /// 視線の方位角（度、0=北, 90=東, 180=南, 270=西）。
    /// </summary>
    public double ViewAzimuthDeg { get; init; } = 180.0;

    /// <summary>
    /// 視線の仰角（度）。
    /// </summary>
    public double ViewAltitudeDeg { get; init; } = 50.0;

    /// <summary>
    /// 水平視野角（度）。
    /// </summary>
    public double FieldOfViewDeg { get; init; } = 120.0;

    /// <summary>
    /// 星座線を描画するかどうか。
    /// </summary>
    public bool ShowConstellationLines { get; init; } = true;

    /// <summary>
    /// 星座名（日本語）を描画するかどうか。
    /// </summary>
    public bool ShowConstellationNames { get; init; } = true;

    /// <summary>
    /// 有名星座のみに絞って星座線・星座名を描画するかどうか。
    /// </summary>
    public bool FamousConstellationsOnly { get; init; } = true;

    /// <summary>
    /// 星座線の不透明度（0.05〜1.0）。
    /// </summary>
    public double ConstellationLineOpacity { get; init; } = 0.20;

    /// <summary>
    /// 天の川を描画するかどうか。
    /// </summary>
    public bool ShowMilkyWay { get; init; } = true;

    /// <summary>
    /// 天の川の明るさ倍率（0.10〜1.50）。
    /// </summary>
    public double MilkyWayIntensity { get; init; } = 0.50;

    /// <summary>
    /// 月（実際の満ち欠けを再現）を描画するかどうか。
    /// </summary>
    public bool ShowMoon { get; init; } = true;

    /// <summary>
    /// 惑星（水星・金星・火星・木星・土星）を描画するかどうか。
    /// </summary>
    public bool ShowPlanets { get; init; } = true;

    /// <summary>
    /// 星の全体的な明るさ倍率（0.5〜1.8）。
    /// </summary>
    public double StarBrightness { get; init; } = 1.0;

    /// <summary>
    /// 再現する空の観測日時（UTC）。
    /// </summary>
    public DateTimeOffset ObservationTimeUtc { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// 共通仮想カメラの焦点距離オーバーライド（ピクセル単位、マルチモニターパノラマ時のみ指定）。
    /// </summary>
    public double? FocalLengthPxOverride { get; init; }

    /// <summary>
    /// オフアクシス投影中心のX座標オーバーライド（モニター左端基準ピクセル、マルチモニターパノラマ時のみ指定）。
    /// </summary>
    public double? PrincipalXOverride { get; init; }

    /// <summary>
    /// オフアクシス投影中心のY座標オーバーライド（モニター上端基準ピクセル、マルチモニターパノラマ時のみ指定）。
    /// </summary>
    public double? PrincipalYOverride { get; init; }

    /// <summary>
    /// マルチモニター間で星や線のスケールを揃えるための基準短辺ピクセル数オーバーライド。
    /// </summary>
    public int? ReferenceShortEdgePxOverride { get; init; }

    /// <summary>
    /// 物理サイズ補正時に星・線・文字の実寸見た目を揃える描画スケール倍率オーバーライド。
    /// </summary>
    public float? RenderScaleOverride { get; init; }

    /// <summary>
    /// <see cref="AppSettings"/> から指定解像度・指定日時の描画オプションを構築します。
    /// </summary>
    public static SkyRenderOptions FromSettings(
        AppSettings settings,
        int width,
        int height,
        DateTimeOffset? observationTimeUtc = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        AppSettings normalized = settings.Clone();
        normalized.Normalize();

        return new SkyRenderOptions
        {
            Width = Math.Clamp(width, 64, 7680),
            Height = Math.Clamp(height, 64, 4320),
            LatitudeDeg = normalized.LatitudeDeg,
            LongitudeDeg = normalized.LongitudeDeg,
            ViewAzimuthDeg = normalized.ViewAzimuthDeg,
            ViewAltitudeDeg = normalized.ViewAltitudeDeg,
            FieldOfViewDeg = normalized.FieldOfViewDeg,
            ShowConstellationLines = normalized.ShowConstellationLines,
            ShowConstellationNames = normalized.ShowConstellationNames,
            FamousConstellationsOnly = normalized.FamousConstellationsOnly,
            ConstellationLineOpacity = normalized.ConstellationLineOpacity,
            ShowMilkyWay = normalized.ShowMilkyWay,
            MilkyWayIntensity = normalized.MilkyWayIntensity,
            ShowMoon = normalized.ShowMoon,
            ShowPlanets = normalized.ShowPlanets,
            StarBrightness = normalized.StarBrightness,
            ObservationTimeUtc = (observationTimeUtc ?? DateTimeOffset.UtcNow).ToUniversalTime()
        };
    }
}
