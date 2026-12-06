#nullable enable

using System;
using System.Collections.Generic;
using StarryDesktop.Core.Astronomy;

namespace StarryDesktop.Core.Settings;

/// <summary>
/// マルチモニター接続時の壁紙表示モードを表します。
/// </summary>
public enum MultiMonitorMode
{
    /// <summary>
    /// 物理配置と物理サイズに合わせて1枚の連続した星空として繋げて表示します。
    /// </summary>
    Panorama = 0,

    /// <summary>
    /// 全モニターに同じ方角・仰角の星空を表示します。
    /// </summary>
    SameView = 1,

    /// <summary>
    /// モニターごとに個別の方角・仰角を割り当てて表示します。
    /// </summary>
    PerMonitor = 2
}

/// <summary>
/// モニター別の視界方角・仰角設定を保持します。
/// </summary>
public sealed class MonitorViewOverride
{
    /// <summary>
    /// Windows が識別するモニターデバイスID。
    /// </summary>
    public string MonitorId { get; set; } = string.Empty;

    /// <summary>
    /// このモニターに割り当てる視線方位角（度）。
    /// </summary>
    public double ViewAzimuthDeg { get; set; } = 180.0;

    /// <summary>
    /// このモニターに割り当てる視線仰角（度）。
    /// </summary>
    public double ViewAltitudeDeg { get; set; } = 50.0;
}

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
    public double ViewAltitudeDeg { get; set; } = 50.0;

    /// <summary>
    /// 水平視野角（度、45〜120）。
    /// </summary>
    public double FieldOfViewDeg { get; set; } = 120.0;

    /// <summary>
    /// マルチモニター時に配置に合わせて方角を繋げてパノラマ表示するかどうか（後方互換用）。
    /// </summary>
    public bool EnablePanoramaMultiMonitor { get; set; } = true;

    /// <summary>
    /// マルチモニター接続時の表示モード。未設定（null）の場合は <see cref="EnablePanoramaMultiMonitor"/> から解決されます。
    /// </summary>
    public MultiMonitorMode? MultiMonitorMode { get; set; }

    /// <summary>
    /// 「モニターごとに方角を分ける」選択時の各モニター個別視界設定一覧。
    /// </summary>
    public List<MonitorViewOverride> PerMonitorViews { get; set; } = [];

    /// <summary>
    /// 壁紙を自動更新する間隔（分、1〜180）。
    /// </summary>
    public int UpdateIntervalMinutes { get; set; } = 5;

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
    public double ConstellationLineOpacity { get; set; } = 0.20;

    /// <summary>
    /// 天の川を描画するかどうか。
    /// </summary>
    public bool ShowMilkyWay { get; set; } = true;

    /// <summary>
    /// 天の川の明るさ倍率（0.10〜1.50）。
    /// </summary>
    public double MilkyWayIntensity { get; set; } = 0.50;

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
    /// 旧設定互換を含めて有効なマルチモニター表示モードを解決します。
    /// </summary>
    public MultiMonitorMode GetResolvedMultiMonitorMode()
    {
        if (MultiMonitorMode is { } mode && Enum.IsDefined(mode))
        {
            return mode;
        }

        return EnablePanoramaMultiMonitor
            ? Settings.MultiMonitorMode.Panorama
            : Settings.MultiMonitorMode.SameView;
    }

    /// <summary>
    /// モニターIDをキー（大文字小文字無視）とする個別視界設定マップを構築します。
    /// </summary>
    public IReadOnlyDictionary<string, (double AzimuthDeg, double AltitudeDeg)> BuildPerMonitorViewMap()
    {
        var map = new Dictionary<string, (double AzimuthDeg, double AltitudeDeg)>(StringComparer.OrdinalIgnoreCase);
        if (PerMonitorViews is null)
        {
            return map;
        }

        foreach (MonitorViewOverride item in PerMonitorViews)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.MonitorId))
            {
                continue;
            }

            double az = AstroCalculator.NormalizeDegrees(double.IsFinite(item.ViewAzimuthDeg) ? item.ViewAzimuthDeg : ViewAzimuthDeg);
            double alt = SanitizeClamp(item.ViewAltitudeDeg, 5.0, 85.0, ViewAltitudeDeg);
            map[item.MonitorId.Trim()] = (az, alt);
        }

        return map;
    }

    /// <summary>
    /// 全設定値を有効範囲内に正規化し、NaN/Infinity等の異常値を安全な既定値へ補正します。
    /// </summary>
    public void Normalize()
    {
        LatitudeDeg = SanitizeClamp(LatitudeDeg, -90.0, 90.0, 35.68);
        LongitudeDeg = SanitizeClamp(LongitudeDeg, -180.0, 180.0, 139.77);
        ViewAzimuthDeg = AstroCalculator.NormalizeDegrees(double.IsFinite(ViewAzimuthDeg) ? ViewAzimuthDeg : 180.0);
        ViewAltitudeDeg = SanitizeClamp(ViewAltitudeDeg, 5.0, 85.0, 50.0);
        FieldOfViewDeg = SanitizeClamp(FieldOfViewDeg, 45.0, 120.0, 120.0);

        MultiMonitorMode resolvedMode = GetResolvedMultiMonitorMode();
        MultiMonitorMode = resolvedMode;
        EnablePanoramaMultiMonitor = resolvedMode == Settings.MultiMonitorMode.Panorama;

        if (PerMonitorViews is null)
        {
            PerMonitorViews = [];
        }
        else
        {
            // 空ID除外・同一ID重複排除（後勝ち）および値域正規化を行う
            var deduped = new Dictionary<string, MonitorViewOverride>(StringComparer.OrdinalIgnoreCase);
            var orderedKeys = new List<string>(PerMonitorViews.Count);
            foreach (MonitorViewOverride item in PerMonitorViews)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.MonitorId))
                {
                    continue;
                }

                string key = item.MonitorId.Trim();
                if (!deduped.ContainsKey(key))
                {
                    orderedKeys.Add(key);
                }

                deduped[key] = new MonitorViewOverride
                {
                    MonitorId = key,
                    ViewAzimuthDeg = AstroCalculator.NormalizeDegrees(double.IsFinite(item.ViewAzimuthDeg) ? item.ViewAzimuthDeg : ViewAzimuthDeg),
                    ViewAltitudeDeg = SanitizeClamp(item.ViewAltitudeDeg, 5.0, 85.0, ViewAltitudeDeg)
                };
            }

            var normalizedList = new List<MonitorViewOverride>(orderedKeys.Count);
            foreach (string key in orderedKeys)
            {
                normalizedList.Add(deduped[key]);
            }

            PerMonitorViews = normalizedList;
        }

        // 0以下の不正値は最高頻度の1分ではなく既定の5分へ安全にフォールバックし、正の値は1〜180分へ収める
        UpdateIntervalMinutes = UpdateIntervalMinutes <= 0
            ? 5
            : Math.Clamp(UpdateIntervalMinutes, 1, 180);
        ConstellationLineOpacity = SanitizeClamp(ConstellationLineOpacity, 0.05, 1.0, 0.20);
        MilkyWayIntensity = SanitizeClamp(MilkyWayIntensity, 0.10, 1.50, 0.50);
        StarBrightness = SanitizeClamp(StarBrightness, 0.5, 1.8, 1.0);
    }

    /// <summary>
    /// 設定の独立した複製を作成します。
    /// </summary>
    public AppSettings Clone()
    {
        var clonedPerMonitor = new List<MonitorViewOverride>(PerMonitorViews?.Count ?? 0);
        if (PerMonitorViews is not null)
        {
            foreach (MonitorViewOverride item in PerMonitorViews)
            {
                if (item is null)
                {
                    continue;
                }

                clonedPerMonitor.Add(new MonitorViewOverride
                {
                    MonitorId = item.MonitorId,
                    ViewAzimuthDeg = item.ViewAzimuthDeg,
                    ViewAltitudeDeg = item.ViewAltitudeDeg
                });
            }
        }

        return new AppSettings
        {
            LatitudeDeg = LatitudeDeg,
            LongitudeDeg = LongitudeDeg,
            ViewAzimuthDeg = ViewAzimuthDeg,
            ViewAltitudeDeg = ViewAltitudeDeg,
            FieldOfViewDeg = FieldOfViewDeg,
            EnablePanoramaMultiMonitor = EnablePanoramaMultiMonitor,
            MultiMonitorMode = MultiMonitorMode,
            PerMonitorViews = clonedPerMonitor,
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
