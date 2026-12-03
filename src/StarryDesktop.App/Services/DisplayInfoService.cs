#nullable enable

using System;
using System.Runtime.InteropServices;
using WinForms = System.Windows.Forms;

namespace StarryDesktop.App.Services;

/// <summary>
/// Windows のモニター解像度情報を取得するサービスです。
/// </summary>
public static class DisplayInfoService
{
    private const int EnumCurrentSettings = -1;

    /// <summary>
    /// プライマリモニターの物理ピクセル解像度（幅・高さ）を取得します。
    /// DPIスケーリングの影響を受けない実ピクセル値を優先して取得します。
    /// </summary>
    public static (int Width, int Height) GetPrimaryMonitorResolution()
    {
        try
        {
            var devMode = new DevMode
            {
                dmSize = (short)Marshal.SizeOf<DevMode>()
            };

            if (EnumDisplaySettingsW(null, EnumCurrentSettings, ref devMode) &&
                devMode.dmPelsWidth > 0 &&
                devMode.dmPelsHeight > 0)
            {
                return (devMode.dmPelsWidth, devMode.dmPelsHeight);
            }
        }
        catch (Exception)
        {
            // Win32呼び出しに失敗した場合はWinForms情報へフォールバックする
        }

        WinForms.Screen? primary = WinForms.Screen.PrimaryScreen;
        if (primary is not null && primary.Bounds.Width > 0 && primary.Bounds.Height > 0)
        {
            return (primary.Bounds.Width, primary.Bounds.Height);
        }

        return (1920, 1080);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettingsW(
        string? lpszDeviceName,
        int iModeNum,
        ref DevMode lpDevMode);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        private const int CchDeviceName = 32;
        private const int CchFormName = 32;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CchDeviceName)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CchFormName)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }
}
