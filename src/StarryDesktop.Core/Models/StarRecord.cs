#nullable enable

namespace StarryDesktop.Core.Models;

/// <summary>
/// 恒星カタログから読み込んだ単一の恒星データを表します。
/// </summary>
/// <param name="Id">Hipparcos等のカタログ識別子。</param>
/// <param name="RightAscensionDeg">赤経（度、0以上360未満）。</param>
/// <param name="DeclinationDeg">赤緯（度、-90から+90）。</param>
/// <param name="Magnitude">見かけの等級（値が小さいほど明るい）。</param>
/// <param name="BvColorIndex">B-V色指数（欠損時はnull）。</param>
public sealed record StarRecord(
    int Id,
    double RightAscensionDeg,
    double DeclinationDeg,
    double Magnitude,
    double? BvColorIndex);
