#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using StarryDesktop.Core.Settings;

namespace StarryDesktop.Core.Astronomy;

/// <summary>
/// ディスプレイの仮想デスクトップ上の配置座標・物理解像度・EDID由来の物理寸法を表します。
/// </summary>
/// <param name="MonitorId">OSが識別するモニターID（フォールバック時は空文字）。</param>
/// <param name="Left">仮想デスクトップ上の左端X座標（ピクセル）。</param>
/// <param name="Top">仮想デスクトップ上の上端Y座標（ピクセル）。</param>
/// <param name="Width">モニターの幅（ピクセル）。</param>
/// <param name="Height">モニターの高さ（ピクセル）。</param>
/// <param name="PhysicalWidthMm">画面表示領域の物理幅（mm、取得不可時は null）。</param>
/// <param name="PhysicalHeightMm">画面表示領域の物理高さ（mm、取得不可時は null）。</param>
/// <param name="DisplayName">EDIDから取得したモニター名称（取得不可時は null）。</param>
public sealed record MonitorDescriptor(
    string MonitorId,
    int Left,
    int Top,
    int Width,
    int Height,
    double? PhysicalWidthMm = null,
    double? PhysicalHeightMm = null,
    string? DisplayName = null)
{
    /// <summary>
    /// 物理寸法から算出した対角インチ数（取得不可時は null）。
    /// </summary>
    public double? DiagonalInches =>
        PhysicalWidthMm is > 0.0 && PhysicalHeightMm is > 0.0
            ? Math.Sqrt(PhysicalWidthMm.Value * PhysicalWidthMm.Value + PhysicalHeightMm.Value * PhysicalHeightMm.Value) / 25.4
            : null;
}

/// <summary>
/// 各モニターごとに割り当てられたレンダリング視界（方位角・仰角および共通仮想カメラ用オフアクシス投影パラメータ）を表します。
/// </summary>
/// <param name="Monitor">対象モニター情報。</param>
/// <param name="ViewAzimuthDeg">このモニターに割り当てる視線方位角（度）。</param>
/// <param name="ViewAltitudeDeg">このモニターに割り当てる視線仰角（度）。</param>
/// <param name="FocalLengthPx">共通仮想カメラの焦点距離（ピクセル単位、独立描画時は null）。</param>
/// <param name="PrincipalX">モニター左端基準の投影中心X座標（ピクセル、独立描画時は null）。</param>
/// <param name="PrincipalY">モニター上端基準の投影中心Y座標（ピクセル、独立描画時は null）。</param>
/// <param name="ReferenceShortEdgePx">マルチモニター間で星や線のスケールを揃える基準短辺ピクセル数（独立描画時は null）。</param>
/// <param name="RenderScaleOverride">物理サイズ補正時に星・線・文字の実寸見た目を揃える描画スケール倍率（未使用時は null）。</param>
public sealed record MonitorViewPlan(
    MonitorDescriptor Monitor,
    double ViewAzimuthDeg,
    double ViewAltitudeDeg,
    double? FocalLengthPx = null,
    double? PrincipalX = null,
    double? PrincipalY = null,
    int? ReferenceShortEdgePx = null,
    float? RenderScaleOverride = null);

/// <summary>
/// マルチモニター配置および物理サイズ（EDID）に応じて各モニターへ割り当てる視界プランを算出します。
/// </summary>
public static class MonitorLayoutCalculator
{
    /// <summary>
    /// 3画面横並びや広角設定時に全体の透視投影歪みが破綻するのを防ぐための総視野角上限（度）。
    /// </summary>
    private const double MaxTotalFovDeg = 135.0;

    /// <summary>
    /// 24インチ フルHD相当（約0.276 mm/px）を基準描画スケール 1.0x とするための参照ピクセルピッチ（mm）。
    /// </summary>
    private const double ReferencePixelPitchMm = 0.276;

    /// <summary>
    /// 物理サイズが1台も取得できない環境用のフォールバックピクセルピッチ（96 DPI 相当）。
    /// </summary>
    private const double FallbackPixelPitchMm = 25.4 / 96.0;

    private sealed class PhysicalPlacement
    {
        public MonitorDescriptor Monitor { get; init; } = null!;
        public double MmPerPx { get; init; }
        public double PhysW { get; init; }
        public double PhysH { get; init; }
        public double PhysLeft { get; set; }
        public double PhysTop { get; set; }
        public bool IsPlaced { get; set; }
    }

    /// <summary>
    /// 旧シグネチャ互換のオーバーロードです。<paramref name="enablePanorama"/> に応じてパノラマまたは同一表示でプランを生成します。
    /// </summary>
    public static IReadOnlyList<MonitorViewPlan> BuildViewPlans(
        IReadOnlyList<MonitorDescriptor> monitors,
        double baseAzimuthDeg,
        double baseAltitudeDeg,
        double fieldOfViewDeg,
        bool enablePanorama)
    {
        return BuildViewPlans(
            monitors,
            baseAzimuthDeg,
            baseAltitudeDeg,
            fieldOfViewDeg,
            enablePanorama ? MultiMonitorMode.Panorama : MultiMonitorMode.SameView,
            perMonitorOverrides: null);
    }

    /// <summary>
    /// モニター配置・物理サイズ・表示モードおよびモニター別視界設定から、各モニターの描画視界プランを生成します。
    /// </summary>
    public static IReadOnlyList<MonitorViewPlan> BuildViewPlans(
        IReadOnlyList<MonitorDescriptor> monitors,
        double baseAzimuthDeg,
        double baseAltitudeDeg,
        double fieldOfViewDeg,
        MultiMonitorMode mode,
        IReadOnlyDictionary<string, (double AzimuthDeg, double AltitudeDeg)>? perMonitorOverrides = null)
    {
        ArgumentNullException.ThrowIfNull(monitors);

        if (monitors.Count == 0)
        {
            return [];
        }

        double normalizedAz = AstroCalculator.NormalizeDegrees(baseAzimuthDeg);
        double clampedAlt = Math.Clamp(baseAltitudeDeg, 5.0, 85.0);

        List<MonitorDescriptor> sorted = monitors
            .OrderBy(m => m.Left)
            .ThenBy(m => m.Top)
            .ToList();

        if (mode == MultiMonitorMode.PerMonitor)
        {
            var perMonitorPlans = new List<MonitorViewPlan>(sorted.Count);
            foreach (MonitorDescriptor monitor in sorted)
            {
                double az = normalizedAz;
                double alt = clampedAlt;

                if (perMonitorOverrides is not null &&
                    !string.IsNullOrWhiteSpace(monitor.MonitorId) &&
                    perMonitorOverrides.TryGetValue(monitor.MonitorId, out (double AzimuthDeg, double AltitudeDeg) custom))
                {
                    az = AstroCalculator.NormalizeDegrees(double.IsFinite(custom.AzimuthDeg) ? custom.AzimuthDeg : normalizedAz);
                    alt = Math.Clamp(double.IsFinite(custom.AltitudeDeg) ? custom.AltitudeDeg : clampedAlt, 5.0, 85.0);
                }

                perMonitorPlans.Add(new MonitorViewPlan(monitor, az, alt));
            }

            return perMonitorPlans;
        }

        if (sorted.Count == 1 || mode == MultiMonitorMode.SameView)
        {
            var unified = new List<MonitorViewPlan>(sorted.Count);
            foreach (MonitorDescriptor monitor in sorted)
            {
                unified.Add(new MonitorViewPlan(monitor, normalizedAz, clampedAlt));
            }

            return unified;
        }

        // Panorama モード（2台以上）：少なくとも1台で有効な物理寸法が取得できている場合は実寸ベースで接続する
        var validPitches = new List<double>(sorted.Count);
        double?[] measuredPitches = new double?[sorted.Count];

        for (int i = 0; i < sorted.Count; i++)
        {
            MonitorDescriptor m = sorted[i];
            (double? wMm, double? hMm) = EdidParser.AlignPhysicalOrientation(
                m.PhysicalWidthMm,
                m.PhysicalHeightMm,
                m.Width,
                m.Height);

            if (wMm is > 0.0 && hMm is > 0.0 && m.Width > 0 && m.Height > 0)
            {
                double pitch = 0.5 * (wMm.Value / m.Width + hMm.Value / m.Height);
                measuredPitches[i] = pitch;
                validPitches.Add(pitch);
            }
        }

        if (validPitches.Count == 0)
        {
            return BuildPixelPanoramaPlans(sorted, normalizedAz, clampedAlt, fieldOfViewDeg);
        }

        double averagePitch = validPitches.Count > 0 ? validPitches.Average() : FallbackPixelPitchMm;
        return BuildPhysicalPanoramaPlans(sorted, measuredPitches, averagePitch, normalizedAz, clampedAlt, fieldOfViewDeg);
    }

    private static IReadOnlyList<MonitorViewPlan> BuildPixelPanoramaPlans(
        IReadOnlyList<MonitorDescriptor> sorted,
        double normalizedAz,
        double clampedAlt,
        double fieldOfViewDeg)
    {
        int minLeft = sorted.Min(m => m.Left);
        int maxRight = sorted.Max(m => m.Left + m.Width);
        int minTop = sorted.Min(m => m.Top);
        int maxBottom = sorted.Max(m => m.Top + m.Height);

        int totalWidth = Math.Max(1, maxRight - minLeft);
        int totalHeight = Math.Max(1, maxBottom - minTop);
        double groupCenterX = (minLeft + maxRight) * 0.5;
        double groupCenterY = (minTop + maxBottom) * 0.5;

        double clampedFov = Math.Clamp(fieldOfViewDeg, 45.0, 120.0);
        int refWidth = Math.Max(1, sorted.Max(m => m.Width));

        // 1モニター基準の焦点距離を基本としつつ、全体視野角が上限を超えないよう焦点距離の下限を確保する
        double baseFocalPx = SkyCamera.CalculateFocalLengthPx(refWidth, clampedFov);
        double minFocalW = SkyCamera.CalculateFocalLengthPx(totalWidth, MaxTotalFovDeg);
        double minFocalH = SkyCamera.CalculateFocalLengthPx(totalHeight, MaxTotalFovDeg);
        double focalLengthPx = Math.Max(baseFocalPx, Math.Max(minFocalW, minFocalH));

        int referenceShortEdgePx = Math.Max(1, sorted.Min(m => Math.Min(m.Width, m.Height)));

        var plans = new List<MonitorViewPlan>(sorted.Count);
        foreach (MonitorDescriptor monitor in sorted)
        {
            double principalX = groupCenterX - monitor.Left;
            double principalY = groupCenterY - monitor.Top;

            plans.Add(new MonitorViewPlan(
                monitor,
                normalizedAz,
                clampedAlt,
                focalLengthPx,
                principalX,
                principalY,
                referenceShortEdgePx));
        }

        return plans;
    }

    private static IReadOnlyList<MonitorViewPlan> BuildPhysicalPanoramaPlans(
        IReadOnlyList<MonitorDescriptor> sorted,
        double?[] measuredPitches,
        double fallbackPitch,
        double normalizedAz,
        double clampedAlt,
        double fieldOfViewDeg)
    {
        var nodes = new List<PhysicalPlacement>(sorted.Count);
        for (int i = 0; i < sorted.Count; i++)
        {
            MonitorDescriptor m = sorted[i];
            double pitch = measuredPitches[i] ?? fallbackPitch;
            nodes.Add(new PhysicalPlacement
            {
                Monitor = m,
                MmPerPx = pitch,
                PhysW = m.Width * pitch,
                PhysH = m.Height * pitch
            });
        }

        // 先頭モニターを物理座標系の原点 (0, 0) に置き、隣接関係（エッジ接触）を優先して実寸位置を連結する
        nodes[0].PhysLeft = 0.0;
        nodes[0].PhysTop = 0.0;
        nodes[0].IsPlaced = true;

        var placed = new List<PhysicalPlacement>(nodes.Count) { nodes[0] };
        int remaining = nodes.Count - 1;

        while (remaining > 0)
        {
            bool placedAnyAdjacent = false;

            foreach (PhysicalPlacement candidate in nodes)
            {
                if (candidate.IsPlaced)
                {
                    continue;
                }

                foreach (PhysicalPlacement anchor in placed)
                {
                    if (TryPlaceAdjacentPhysically(anchor, candidate))
                    {
                        candidate.IsPlaced = true;
                        placed.Add(candidate);
                        remaining--;
                        placedAnyAdjacent = true;
                        break;
                    }
                }
            }

            if (placedAnyAdjacent)
            {
                continue;
            }

            // エッジ接触していない孤立モニターは、仮想画面中心が最も近い配置済みモニターから平均ピッチ換算で配置する
            PhysicalPlacement? bestCandidate = null;
            PhysicalPlacement? bestAnchor = null;
            double bestDistSq = double.MaxValue;

            foreach (PhysicalPlacement candidate in nodes)
            {
                if (candidate.IsPlaced)
                {
                    continue;
                }

                double cx = candidate.Monitor.Left + candidate.Monitor.Width * 0.5;
                double cy = candidate.Monitor.Top + candidate.Monitor.Height * 0.5;

                foreach (PhysicalPlacement anchor in placed)
                {
                    double ax = anchor.Monitor.Left + anchor.Monitor.Width * 0.5;
                    double ay = anchor.Monitor.Top + anchor.Monitor.Height * 0.5;
                    double distSq = (cx - ax) * (cx - ax) + (cy - ay) * (cy - ay);
                    if (distSq < bestDistSq)
                    {
                        bestDistSq = distSq;
                        bestCandidate = candidate;
                        bestAnchor = anchor;
                    }
                }
            }

            if (bestCandidate is null || bestAnchor is null)
            {
                break;
            }

            double avgPitch = 0.5 * (bestAnchor.MmPerPx + bestCandidate.MmPerPx);
            double anchorCenterX = bestAnchor.Monitor.Left + bestAnchor.Monitor.Width * 0.5;
            double anchorCenterY = bestAnchor.Monitor.Top + bestAnchor.Monitor.Height * 0.5;
            double candCenterX = bestCandidate.Monitor.Left + bestCandidate.Monitor.Width * 0.5;
            double candCenterY = bestCandidate.Monitor.Top + bestCandidate.Monitor.Height * 0.5;

            double anchorPhysCenterX = bestAnchor.PhysLeft + bestAnchor.PhysW * 0.5;
            double anchorPhysCenterY = bestAnchor.PhysTop + bestAnchor.PhysH * 0.5;

            bestCandidate.PhysLeft = anchorPhysCenterX + (candCenterX - anchorCenterX) * avgPitch - bestCandidate.PhysW * 0.5;
            bestCandidate.PhysTop = anchorPhysCenterY + (candCenterY - anchorCenterY) * avgPitch - bestCandidate.PhysH * 0.5;
            bestCandidate.IsPlaced = true;
            placed.Add(bestCandidate);
            remaining--;
        }

        double physMinLeft = nodes.Min(n => n.PhysLeft);
        double physMaxRight = nodes.Max(n => n.PhysLeft + n.PhysW);
        double physMinTop = nodes.Min(n => n.PhysTop);
        double physMaxBottom = nodes.Max(n => n.PhysTop + n.PhysH);

        double physTotalW = Math.Max(1.0, physMaxRight - physMinLeft);
        double physTotalH = Math.Max(1.0, physMaxBottom - physMinTop);
        double physCenterX = (physMinLeft + physMaxRight) * 0.5;
        double physCenterY = (physMinTop + physMaxBottom) * 0.5;

        double halfFovRad = AstroCalculator.DegreesToRadians(Math.Clamp(fieldOfViewDeg, 45.0, 120.0)) * 0.5;
        double maxHalfFovRad = AstroCalculator.DegreesToRadians(MaxTotalFovDeg) * 0.5;
        double refPhysWidthMm = nodes.Max(n => n.PhysW);

        double baseFocalMm = (refPhysWidthMm * 0.5) / Math.Tan(halfFovRad);
        double minFocalW = (physTotalW * 0.5) / Math.Tan(maxHalfFovRad);
        double minFocalH = (physTotalH * 0.5) / Math.Tan(maxHalfFovRad);
        double focalLengthMm = Math.Max(baseFocalMm, Math.Max(minFocalW, minFocalH));

        int referenceShortEdgePx = Math.Max(1, sorted.Min(m => Math.Min(m.Width, m.Height)));

        var plans = new List<MonitorViewPlan>(nodes.Count);
        foreach (PhysicalPlacement node in nodes)
        {
            // 各モニター自身の mm/px で物理カメラをピクセル単位へ換算することで、境界上の角度と実寸サイズを一致させる
            double focalLengthPx = focalLengthMm / node.MmPerPx;
            double principalX = (physCenterX - node.PhysLeft) / node.MmPerPx;
            double principalY = (physCenterY - node.PhysTop) / node.MmPerPx;
            float renderScale = (float)Math.Clamp(ReferencePixelPitchMm / node.MmPerPx, 0.45, 3.5);

            plans.Add(new MonitorViewPlan(
                node.Monitor,
                normalizedAz,
                clampedAlt,
                focalLengthPx,
                principalX,
                principalY,
                referenceShortEdgePx,
                renderScale));
        }

        return plans;
    }

    private static bool TryPlaceAdjacentPhysically(PhysicalPlacement anchor, PhysicalPlacement candidate)
    {
        const int edgeTolerancePx = 2;

        MonitorDescriptor a = anchor.Monitor;
        MonitorDescriptor c = candidate.Monitor;

        int aRight = a.Left + a.Width;
        int aBottom = a.Top + a.Height;
        int cRight = c.Left + c.Width;
        int cBottom = c.Top + c.Height;

        bool sharesVerticalSpan = Math.Min(aBottom, cBottom) > Math.Max(a.Top, c.Top);
        bool touchesRightOfAnchor = Math.Abs(c.Left - aRight) <= edgeTolerancePx;
        bool touchesLeftOfAnchor = Math.Abs(cRight - a.Left) <= edgeTolerancePx;

        if (sharesVerticalSpan && (touchesRightOfAnchor || touchesLeftOfAnchor))
        {
            candidate.PhysLeft = touchesRightOfAnchor
                ? anchor.PhysLeft + anchor.PhysW
                : anchor.PhysLeft - candidate.PhysW;

            bool topAligned = Math.Abs(c.Top - a.Top) <= edgeTolerancePx;
            bool bottomAligned = Math.Abs(cBottom - aBottom) <= edgeTolerancePx;

            if (topAligned && bottomAligned)
            {
                // 同解像度同士の横並びでは物理中心の高さを揃えて違和感なく連結する
                candidate.PhysTop = anchor.PhysTop + (anchor.PhysH - candidate.PhysH) * 0.5;
            }
            else if (topAligned)
            {
                candidate.PhysTop = anchor.PhysTop;
            }
            else if (bottomAligned)
            {
                candidate.PhysTop = anchor.PhysTop + anchor.PhysH - candidate.PhysH;
            }
            else
            {
                double relY = ((c.Top + c.Height * 0.5) - a.Top) / (double)Math.Max(1, a.Height);
                candidate.PhysTop = anchor.PhysTop + relY * anchor.PhysH - candidate.PhysH * 0.5;
            }

            return true;
        }

        bool sharesHorizontalSpan = Math.Min(aRight, cRight) > Math.Max(a.Left, c.Left);
        bool touchesBottomOfAnchor = Math.Abs(c.Top - aBottom) <= edgeTolerancePx;
        bool touchesTopOfAnchor = Math.Abs(cBottom - a.Top) <= edgeTolerancePx;

        if (sharesHorizontalSpan && (touchesBottomOfAnchor || touchesTopOfAnchor))
        {
            candidate.PhysTop = touchesBottomOfAnchor
                ? anchor.PhysTop + anchor.PhysH
                : anchor.PhysTop - candidate.PhysH;

            bool leftAligned = Math.Abs(c.Left - a.Left) <= edgeTolerancePx;
            bool rightAligned = Math.Abs(cRight - aRight) <= edgeTolerancePx;

            if (leftAligned && rightAligned)
            {
                candidate.PhysLeft = anchor.PhysLeft + (anchor.PhysW - candidate.PhysW) * 0.5;
            }
            else if (leftAligned)
            {
                candidate.PhysLeft = anchor.PhysLeft;
            }
            else if (rightAligned)
            {
                candidate.PhysLeft = anchor.PhysLeft + anchor.PhysW - candidate.PhysW;
            }
            else
            {
                double relX = ((c.Left + c.Width * 0.5) - a.Left) / (double)Math.Max(1, a.Width);
                candidate.PhysLeft = anchor.PhysLeft + relX * anchor.PhysW - candidate.PhysW * 0.5;
            }

            return true;
        }

        return false;
    }
}
