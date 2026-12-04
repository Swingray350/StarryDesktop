#nullable enable

using StarryDesktop.Core.Astronomy;

namespace StarryDesktop.Core.Settings;

/// <summary>
/// 星空壁紙の生成・自動更新に関するユーザー設定を保持します。
/// </summary>
public sealed class AppSettings
{
    /// <summary>
    /// 観測地の緯度（度、-90〜+90）。既定値は東京付近です。
    /// </summary>
    public double LatitudeDeg { get; set; } = 35.68;

    /// <summary>
    /// 観測地の経度（度、-180〜+180）。既定値は東京付近です。
    /// </summary>
    public double LongitudeDeg { get; set; } = 139.77;

    /// <summary>
    /// カメラを向ける方位角（度、0=北, 90=東, 180=南, 270=西）。
    /// </summary>
    public double ViewAzimuthDeg { get; set; } = 180.0;

    /// <summary>
    /// カメラの仰角（度、5〜85）。
    /// </summary>
    public double ViewAltitudeDeg { get; set; } = 38.0;

    /// <summary>
    /// 水平視野角（度、45〜120）。
    /// </summary>
    public double FieldOfViewDeg { get; set; } = 90.0;

    /// <summary>
    /// マルチモニター時に配置に合わせて方角を繋げてパノラマ表示するかどうか。
    /// </summary>
    public bool EnablePanoramaMultiMonitor { get; set; } = true;

    /// <summary>
    /// 壁紙を自動更新する間隔（分、5〜180）。
    /// </summary>
    public int UpdateIntervalMinutes { get; set; } = 15;

    /// <summary>
    /// 星座線を描画するかどうか。
    /// </summary>
    public bool ShowConstellationLines { get; set; } = true;

    /// <summary>
    /// 星座名（日本語）を描画するかどうか。
    /// </summary>
    public bool ShowConstellationNames { get; set; } = true;

    /// <summary>
    /// 有名星座のみに絞って星座線・星座名を描画するかどうか。
    /// </summary>
    public bool FamousConstellationsOnly { get; set; } = true;

    /// <summary>
    /// 星座線の不透明度（0.05〜1.0）。
    /// </summary>
    public double ConstellationLineOpacity { get; set; } = 0.35;

    /// <summary>
    /// 天の川を描画するかどうか。
    /// </summary>
    public bool ShowMilkyWay { get; set; } = true;

    /// <summary>
    /// 天の川の明るさ倍率（0.10〜1.50）。
    /// </summary>
    public double MilkyWayIntensity { get; set; } = 0.65;

    /// <summary>
    /// 月（実際の満ち欠けを再現）を描画するかどうか。
    /// </summary>
    public bool ShowMoon { get; set; } = true;

    /// <summary>
    /// 惑星（水星・金星・火星・木星・土星）を描画するかどうか。
    /// </summary>
    public bool ShowPlanets { get; set; } = true;

    /// <summary>
    /// 星の全体的な明るさ倍率（0.5〜1.8）。
    /// </summary>
    public double StarBrightness { get; set; } = 1.0;

    /// <summary>
    /// 全設定値を有効範囲内に正規化し、NaN/Infinity等の異常値を安全な既定値へ補正します。
    /// </summary>
    public void Normalize()
    {
        LatitudeDeg = SanitizeClamp(LatitudeDeg, -90.0, 90.0, 35.68);
        LongitudeDeg = SanitizeClamp(LongitudeDeg, -180.0, 180.0, 139.77);
        ViewAzimuthDeg = AstroCalculator.NormalizeDegrees(double.IsFinite(ViewAzimuthDeg) ? ViewAzimuthDeg : 180.0);
        ViewAltitudeDeg = SanitizeClamp(ViewAltitudeDeg, 5.0, 85.0, 38.0);
        FieldOfViewDeg = SanitizeClamp(FieldOfViewDeg, 45.0, 120.0, 90.0);
        UpdateIntervalMinutes = Math.Clamp(UpdateIntervalMinutes, 5, 180);
        ConstellationLineOpacity = SanitizeClamp(ConstellationLineOpacity, 0.05, 1.0, 0.35);
        MilkyWayIntensity = SanitizeClamp(MilkyWayIntensity, 0.10, 1.50, 0.65);
        StarBrightness = SanitizeClamp(StarBrightness, 0.5, 1.8, 1.0);
    }

    /// <summary>
    /// 設定の独立した複製を作成します。
    /// </summary>
    public AppSettings Clone()
    {
        return new AppSettings
        {
            LatitudeDeg = LatitudeDeg,
            LongitudeDeg = LongitudeDeg,
            ViewAzimuthDeg = ViewAzimuthDeg,
            ViewAltitudeDeg = ViewAltitudeDeg,
            FieldOfViewDeg = FieldOfViewDeg,
            EnablePanoramaMultiMonitor = EnablePanoramaMultiMonitor,
            UpdateIntervalMinutes = UpdateIntervalMinutes,
            ShowConstellationLines = ShowConstellationLines,
            ShowConstellationNames = ShowConstellationNames,
            FamousConstellationsOnly = FamousConstellationsOnly,
            ConstellationLineOpacity = ConstellationLineOpacity,
            ShowMilkyWay = ShowMilkyWay,
            MilkyWayIntensity = MilkyWayIntensity,
            ShowMoon = ShowMoon,
            ShowPlanets = ShowPlanets,
            StarBrightness = StarBrightness
        };
    }

    private static double SanitizeClamp(double value, double min, double max, double fallback)
    {
        if (!double.IsFinite(value))
        {
            return fallback;
        }

        return Math.Clamp(value, min, max);
    }
}
