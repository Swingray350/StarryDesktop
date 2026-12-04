#nullable enable

using System;
using System.Text;

namespace StarryDesktop.Core.Astronomy;

/// <summary>
/// EDID バイナリから抽出したディスプレイの物理寸法（mm）とモニター名称を保持します。
/// </summary>
/// <param name="PhysicalWidthMm">画面表示領域の物理幅（mm、取得不可時は null）。</param>
/// <param name="PhysicalHeightMm">画面表示領域の物理高さ（mm、取得不可時は null）。</param>
/// <param name="DisplayName">EDID の Monitor Name 記述子（0xFC）から取得した製品名（取得不可時は null）。</param>
public sealed record EdidDisplayInfo(
    double? PhysicalWidthMm,
    double? PhysicalHeightMm,
    string? DisplayName);

/// <summary>
/// VESA EDID 1.3/1.4 バイナリを解析し、モニターの物理サイズ（mm）と製品名を抽出する純粋 C# パーサーです。
/// </summary>
public static class EdidParser
{
    private const int MinimumEdidLength = 128;
    private static readonly byte[] EdidHeader = [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];
    private static readonly int[] DescriptorOffsets = [54, 72, 90, 108];

    private const double MinValidWidthMm = 100.0;
    private const double MaxValidWidthMm = 3000.0;
    private const double MinValidHeightMm = 60.0;
    private const double MaxValidHeightMm = 2000.0;
    private const double MaxDtdToCmDeviationMm = 25.0;

    /// <summary>
    /// 128バイト以上の EDID バイナリを解析し、物理サイズ（mm）と表示名を取得します。
    /// </summary>
    public static bool TryParse(byte[]? edid, out EdidDisplayInfo info)
    {
        info = new EdidDisplayInfo(null, null, null);
        if (edid is null || edid.Length < MinimumEdidLength)
        {
            return false;
        }

        for (int i = 0; i < EdidHeader.Length; i++)
        {
            if (edid[i] != EdidHeader[i])
            {
                return false;
            }
        }

        // 基本構造（byte 21, 22）の cm 単位サイズ。EDID 1.4 の片側 0（アスペクト比指定）は除外する
        double? cmWidthMm = null;
        double? cmHeightMm = null;
        if (edid[21] > 0 && edid[22] > 0)
        {
            cmWidthMm = edid[21] * 10.0;
            cmHeightMm = edid[22] * 10.0;
        }

        double? dtdWidthMm = null;
        double? dtdHeightMm = null;
        string? displayName = null;

        // 4つの18バイト記述子ブロックを走査して、より精度の高い mm 寸法（DTD）と製品名（0xFC）を探す
        foreach (int offset in DescriptorOffsets)
        {
            bool isDetailedTiming = edid[offset] != 0 || edid[offset + 1] != 0;
            if (isDetailedTiming)
            {
                if (dtdWidthMm is null && dtdHeightMm is null)
                {
                    int wMm = edid[offset + 12] | ((edid[offset + 14] & 0xF0) << 4);
                    int hMm = edid[offset + 13] | ((edid[offset + 14] & 0x0F) << 8);
                    dtdWidthMm = wMm;
                    dtdHeightMm = hMm;
                }
            }
            else if (edid[offset + 2] == 0 && edid[offset + 3] == 0xFC && displayName is null)
            {
                displayName = ParseDescriptorAsciiName(edid, offset + 5, 13);
            }
        }

        // 一部ディスプレイは DTD 側に 16x9 等のアスペクト比ダミー値を入れるため、cm 値との整合性を検証してから採用する
        double? finalWidthMm = null;
        double? finalHeightMm = null;

        bool cmValid = IsValidDimensionsMm(cmWidthMm, cmHeightMm);
        bool dtdValid = IsValidDimensionsMm(dtdWidthMm, dtdHeightMm);

        if (dtdValid)
        {
            bool consistentWithCm = !cmValid ||
                (Math.Abs(dtdWidthMm!.Value - cmWidthMm!.Value) <= MaxDtdToCmDeviationMm &&
                 Math.Abs(dtdHeightMm!.Value - cmHeightMm!.Value) <= MaxDtdToCmDeviationMm);

            if (consistentWithCm)
            {
                finalWidthMm = dtdWidthMm;
                finalHeightMm = dtdHeightMm;
            }
            else
            {
                finalWidthMm = cmWidthMm;
                finalHeightMm = cmHeightMm;
            }
        }
        else if (cmValid)
        {
            finalWidthMm = cmWidthMm;
            finalHeightMm = cmHeightMm;
        }

        info = new EdidDisplayInfo(finalWidthMm, finalHeightMm, displayName);
        return true;
    }

    /// <summary>
    /// 縦置き（ピボット）等でピクセル解像度の縦横比と EDID 物理寸法の縦横が逆転している場合、物理寸法を入れ替えて整合させます。
    /// </summary>
    public static (double? WidthMm, double? HeightMm) AlignPhysicalOrientation(
        double? widthMm,
        double? heightMm,
        int pixelWidth,
        int pixelHeight)
    {
        if (widthMm is not > 0.0 || heightMm is not > 0.0 || pixelWidth <= 0 || pixelHeight <= 0)
        {
            return (widthMm, heightMm);
        }

        if (pixelWidth == pixelHeight || Math.Abs(widthMm.Value - heightMm.Value) <= 1e-6)
        {
            return (widthMm, heightMm);
        }

        bool pixelsLandscape = pixelWidth > pixelHeight;
        bool physicalLandscape = widthMm.Value > heightMm.Value;

        return pixelsLandscape != physicalLandscape
            ? (heightMm, widthMm)
            : (widthMm, heightMm);
    }

    /// <summary>
    /// Windows の IDesktopWallpaper モニターデバイスパスから EDID が格納されたレジストリサブキーを構築します。
    /// 例: \\?\DISPLAY#GSM7826#4&amp;288c1842&amp;0&amp;UID53303#{e6f07b5f-...}
    /// </summary>
    public static bool TryBuildRegistrySubKeyFromMonitorId(string? monitorId, out string registrySubKey)
    {
        registrySubKey = string.Empty;
        if (string.IsNullOrWhiteSpace(monitorId))
        {
            return false;
        }

        string trimmed = monitorId.Trim();
        if (trimmed.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring(4);
        }

        string[] parts = trimmed.Split('#');
        if (parts.Length < 3 ||
            string.IsNullOrWhiteSpace(parts[0]) ||
            string.IsNullOrWhiteSpace(parts[1]) ||
            string.IsNullOrWhiteSpace(parts[2]))
        {
            return false;
        }

        if (parts[0].Contains('\\') || parts[1].Contains('\\') || parts[2].Contains('\\'))
        {
            return false;
        }

        registrySubKey = $@"SYSTEM\CurrentControlSet\Enum\{parts[0]}\{parts[1]}\{parts[2]}\Device Parameters";
        return true;
    }

    private static bool IsValidDimensionsMm(double? widthMm, double? heightMm)
    {
        return widthMm is >= MinValidWidthMm and <= MaxValidWidthMm &&
               heightMm is >= MinValidHeightMm and <= MaxValidHeightMm;
    }

    private static string? ParseDescriptorAsciiName(byte[] edid, int startOffset, int maxLength)
    {
        var sb = new StringBuilder(maxLength);
        for (int i = 0; i < maxLength; i++)
        {
            byte b = edid[startOffset + i];
            if (b == 0x0A || b == 0x00)
            {
                break;
            }

            if (b >= 0x20 && b <= 0x7E)
            {
                sb.Append((char)b);
            }
        }

        string trimmed = sb.ToString().Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
