#nullable enable

namespace StarryDesktop.Core.Astronomy;

/// <summary>
/// ディスプレイの仮想デスクトップ上の配置座標と物理解像度を表します。
/// </summary>
/// <param name="MonitorId">OSが識別するモニターID（フォールバック時は空文字）。</param>
/// <param name="Left">仮想デスクトップ上の左端X座標（ピクセル）。</param>
/// <param name="Top">仮想デスクトップ上の上端Y座標（ピクセル）。</param>
/// <param name="Width">モニターの幅（ピクセル）。</param>
/// <param name="Height">モニターの高さ（ピクセル）。</param>
public sealed record MonitorDescriptor(
    string MonitorId,
    int Left,
    int Top,
    int Width,
    int Height);

/// <summary>
/// 各モニターごとに割り当てられたレンダリング視界（方位角・仰角）を表します。
/// </summary>
/// <param name="Monitor">対象モニター情報。</param>
/// <param name="ViewAzimuthDeg">このモニターに割り当てる視線方位角（度）。</param>
/// <param name="ViewAltitudeDeg">このモニターに割り当てる視線仰角（度）。</param>
public sealed record MonitorViewPlan(
    MonitorDescriptor Monitor,
    double ViewAzimuthDeg,
    double ViewAltitudeDeg);

/// <summary>
/// マルチモニター配置に応じて各モニターへ割り当てる視界方角・仰角を算出します。
/// </summary>
public static class MonitorLayoutCalculator
{
    /// <summary>
    /// モニター配置一覧と基準視界から、各モニターの描画視界プランを生成します。
    /// パノラマ有効かつ2台以上の場合は、物理配置（左右・上下）に合わせて方角と仰角を連続的に振り分けます。
    /// </summary>
    public static IReadOnlyList<MonitorViewPlan> BuildViewPlans(
        IReadOnlyList<MonitorDescriptor> monitors,
        double baseAzimuthDeg,
        double baseAltitudeDeg,
        double fieldOfViewDeg,
        bool enablePanorama)
    {
        ArgumentNullException.ThrowIfNull(monitors);

        if (monitors.Count == 0)
        {
            return [];
        }

        double normalizedAz = AstroCalculator.NormalizeDegrees(baseAzimuthDeg);
        double clampedAlt = Math.Clamp(baseAltitudeDeg, 5.0, 85.0);

        if (monitors.Count == 1 || !enablePanorama)
        {
            var unified = new List<MonitorViewPlan>(monitors.Count);
            foreach (MonitorDescriptor monitor in monitors)
            {
                unified.Add(new MonitorViewPlan(monitor, normalizedAz, clampedAlt));
            }

            return unified;
        }

        List<MonitorDescriptor> sorted = monitors
            .OrderBy(m => m.Left)
            .ThenBy(m => m.Top)
            .ToList();

        int minLeft = sorted.Min(m => m.Left);
        int maxRight = sorted.Max(m => m.Left + m.Width);
        int minTop = sorted.Min(m => m.Top);
        int maxBottom = sorted.Max(m => m.Top + m.Height);

        double groupCenterX = (minLeft + maxRight) * 0.5;
        double groupCenterY = (minTop + maxBottom) * 0.5;
        int refWidth = Math.Max(1, sorted.Max(m => m.Width));

        // ベゼル間隔を加味して隣接モニターの星空が自然に繋がるよう視野角の85%を1画面幅あたりの角度幅とする
        double degPerPx = (Math.Clamp(fieldOfViewDeg, 45.0, 120.0) * 0.85) / refWidth;

        var plans = new List<MonitorViewPlan>(sorted.Count);
        foreach (MonitorDescriptor monitor in sorted)
        {
            double cx = monitor.Left + monitor.Width * 0.5;
            double cy = monitor.Top + monitor.Height * 0.5;

            double dx = cx - groupCenterX;
            double dy = groupCenterY - cy; // 画面Yは下向き正のため上方向が正になるよう反転する

            double az = AstroCalculator.NormalizeDegrees(normalizedAz + dx * degPerPx);
            double alt = Math.Clamp(clampedAlt + dy * degPerPx * 0.65, 5.0, 85.0);

            plans.Add(new MonitorViewPlan(monitor, az, alt));
        }

        return plans;
    }
}
