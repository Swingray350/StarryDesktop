#nullable enable

using System.Text;
using StarryDesktop.Core.Astronomy;

namespace StarryDesktop.Tests;

/// <summary>
/// EDID バイナリ解析・縦置き向き補正・デバイスパス変換の単体テストです。
/// </summary>
public sealed class EdidParserTests
{
    [Fact]
    public void TryParse_ValidEdidWithDtdAndMonitorName_ExtractsMillimetersAndName()
    {
        byte[] edid = CreateBaseEdid(cmWidth: 80, cmHeight: 33);
        SetDetailedTimingDimensionsMm(edid, offset: 54, widthMm: 800, heightMm: 334);
        SetMonitorNameDescriptor(edid, offset: 72, name: "LG ULTRAWIDE");

        bool parsed = EdidParser.TryParse(edid, out EdidDisplayInfo info);

        Assert.True(parsed);
        Assert.Equal(800.0, info.PhysicalWidthMm);
        Assert.Equal(334.0, info.PhysicalHeightMm);
        Assert.Equal("LG ULTRAWIDE", info.DisplayName);
    }

    [Fact]
    public void TryParse_DummyAspectRatioInDtd_FallsBackToBasicCentimeterDimensions()
    {
        // 一部モニタ・キャプチャ機器では DTD の mm 欄に 16x9 等のアスペクト比ダミー値が入る
        byte[] edid = CreateBaseEdid(cmWidth: 115, cmHeight: 65);
        SetDetailedTimingDimensionsMm(edid, offset: 54, widthMm: 16, heightMm: 9);
        SetMonitorNameDescriptor(edid, offset: 72, name: "hdmi");

        bool parsed = EdidParser.TryParse(edid, out EdidDisplayInfo info);

        Assert.True(parsed);
        Assert.Equal(1150.0, info.PhysicalWidthMm);
        Assert.Equal(650.0, info.PhysicalHeightMm);
        Assert.Equal("hdmi", info.DisplayName);
    }

    [Fact]
    public void AlignPhysicalOrientation_PortraitPixelsWithLandscapeMm_SwapsDimensions()
    {
        (double? wMm, double? hMm) = EdidParser.AlignPhysicalOrientation(600.0, 330.0, pixelWidth: 1080, pixelHeight: 1920);

        Assert.Equal(330.0, wMm);
        Assert.Equal(600.0, hMm);
    }

    [Fact]
    public void TryBuildRegistrySubKeyFromMonitorId_ValidDesktopWallpaperPath_ReturnsDeviceParametersSubKey()
    {
        const string monitorId = @"\\?\DISPLAY#GSM7826#4&288c1842&0&UID53303#{e6f07b5f-1691-4732-a54a-725d82c61613}";

        bool ok = EdidParser.TryBuildRegistrySubKeyFromMonitorId(monitorId, out string subKey);

        Assert.True(ok);
        Assert.Equal(@"SYSTEM\CurrentControlSet\Enum\DISPLAY\GSM7826\4&288c1842&0&UID53303\Device Parameters", subKey);
    }

    [Fact]
    public void TryParse_InvalidOrTooShortEdid_ReturnsFalse()
    {
        Assert.False(EdidParser.TryParse(null, out _));
        Assert.False(EdidParser.TryParse(new byte[127], out _));

        byte[] badHeader = new byte[128];
        badHeader[0] = 0x12;
        Assert.False(EdidParser.TryParse(badHeader, out _));
    }

    private static byte[] CreateBaseEdid(byte cmWidth, byte cmHeight)
    {
        var edid = new byte[128];
        byte[] header = [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];
        Array.Copy(header, edid, header.Length);
        edid[21] = cmWidth;
        edid[22] = cmHeight;
        return edid;
    }

    private static void SetDetailedTimingDimensionsMm(byte[] edid, int offset, int widthMm, int heightMm)
    {
        // ピクセルクロックに非ゼロ値を入れ、Detailed Timing Descriptor として識別させる
        edid[offset] = 0x02;
        edid[offset + 1] = 0x3A;
        edid[offset + 12] = (byte)(widthMm & 0xFF);
        edid[offset + 13] = (byte)(heightMm & 0xFF);
        edid[offset + 14] = (byte)(((widthMm >> 4) & 0xF0) | ((heightMm >> 8) & 0x0F));
    }

    private static void SetMonitorNameDescriptor(byte[] edid, int offset, string name)
    {
        edid[offset] = 0x00;
        edid[offset + 1] = 0x00;
        edid[offset + 2] = 0x00;
        edid[offset + 3] = 0xFC;
        edid[offset + 4] = 0x00;

        for (int i = 0; i < 13; i++)
        {
            edid[offset + 5 + i] = 0x20;
        }

        byte[] ascii = Encoding.ASCII.GetBytes(name);
        int copyLen = Math.Min(ascii.Length, 13);
        Array.Copy(ascii, 0, edid, offset + 5, copyLen);
        if (copyLen < 13)
        {
            edid[offset + 5 + copyLen] = 0x0A;
        }
    }
}
