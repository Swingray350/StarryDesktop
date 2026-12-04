#nullable enable

namespace StarryDesktop.Core.Models;

/// <summary>
/// 指定時刻における月の地心位置・太陽との位相関係・満ち欠け情報を表します。
/// </summary>
/// <param name="RightAscensionDeg">月の地心赤経（度、0以上360未満）。</param>
/// <param name="DeclinationDeg">月の地心赤緯（度、-90から+90）。</param>
/// <param name="DistanceKm">地球中心から月中心までの距離（km）。</param>
/// <param name="PhaseAngleDeg">満ち欠け描画用の実効離角（度、0=新月, 90=半月, 180=満月）。</param>
/// <param name="IlluminationFraction">輝面比（0.0=新月 〜 1.0=満月）。</param>
/// <param name="MoonAgeDays">概算月齢（日、0.0 〜 約29.53）。</param>
/// <param name="IsWaxing">新月から満月へ向かって満ちていく期間かどうか。</param>
/// <param name="SunRightAscensionDeg">同時刻における太陽の地心赤経（度、明るい側の向き計算用）。</param>
/// <param name="SunDeclinationDeg">同時刻における太陽の地心赤緯（度、明るい側の向き計算用）。</param>
public sealed record MoonState(
    double RightAscensionDeg,
    double DeclinationDeg,
    double DistanceKm,
    double PhaseAngleDeg,
    double IlluminationFraction,
    double MoonAgeDays,
    bool IsWaxing,
    double SunRightAscensionDeg,
    double SunDeclinationDeg);

/// <summary>
/// 指定時刻における惑星の地心位置と見かけの等級を表します。
/// </summary>
/// <param name="Id">惑星識別子（Mercury, Venus, Mars, Jupiter, Saturn）。</param>
/// <param name="JapaneseName">表示用の日本語惑星名。</param>
/// <param name="RightAscensionDeg">地心赤経（度、0以上360未満）。</param>
/// <param name="DeclinationDeg">地心赤緯（度、-90から+90）。</param>
/// <param name="Magnitude">見かけの視等級。</param>
/// <param name="DistanceAu">地球からの距離（天文単位 AU）。</param>
public sealed record PlanetPosition(
    string Id,
    string JapaneseName,
    double RightAscensionDeg,
    double DeclinationDeg,
    double Magnitude,
    double DistanceAu);
