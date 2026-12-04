#nullable enable

namespace StarryDesktop.Core.Models;

/// <summary>
/// 星座線を構成する1本の線分（2つの赤道座標のペア）を表します。
/// </summary>
/// <param name="Ra1Deg">始点の赤経（度、0以上360未満）。</param>
/// <param name="Dec1Deg">始点の赤緯（度、-90から+90）。</param>
/// <param name="Ra2Deg">終点の赤経（度、0以上360未満）。</param>
/// <param name="Dec2Deg">終点の赤緯（度、-90から+90）。</param>
public sealed record ConstellationSegment(
    double Ra1Deg,
    double Dec1Deg,
    double Ra2Deg,
    double Dec2Deg);

/// <summary>
/// 1つの星座（または星座の一部）に属する星座線セットとラベル表示位置を表します。
/// </summary>
/// <param name="Id">IAUの3文字星座略符（例: Ori, UMa）。</param>
/// <param name="JapaneseName">日本語和名（例: オリオン座）。</param>
/// <param name="IsFamous">主要な有名星座に含まれるかどうか。</param>
/// <param name="LabelRaDeg">星座名ラベルを表示する代表赤経（度、0以上360未満）。</param>
/// <param name="LabelDecDeg">星座名ラベルを表示する代表赤緯（度、-90から+90）。</param>
/// <param name="Segments">星座を構成する線分のコレクション。</param>
public sealed record ConstellationLineSet(
    string Id,
    string JapaneseName,
    bool IsFamous,
    double LabelRaDeg,
    double LabelDecDeg,
    IReadOnlyList<ConstellationSegment> Segments);

/// <summary>
/// 一般的に認知度が高い主要星座のIAU 3文字略符セットを提供します。
/// </summary>
public static class FamousConstellations
{
    /// <summary>
    /// 黄道12星座および四季の代表的な主要星座（計31星座）の略符一覧です。
    /// 大文字・小文字を区別せずに照合します。
    /// </summary>
    public static IReadOnlySet<string> Ids { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Ori", "CMa", "CMi", "Gem", "Tau", "Aur", "Per", "UMa", "Leo", "Boo",
        "Vir", "Crv", "Cyg", "Lyr", "Aql", "Sco", "Sgr", "Her", "CrB", "Cas",
        "Peg", "And", "Ari", "Psc", "Aqr", "Cap", "UMi", "Dra", "Cnc", "Lib",
        "Cru"
    };
}
