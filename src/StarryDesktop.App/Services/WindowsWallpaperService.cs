#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace StarryDesktop.App.Services;

/// <summary>
/// 生成した星空PNG画像を Windows デスクトップ壁紙として適用するサービスです。
/// </summary>
public sealed class WindowsWallpaperService
{
    private const uint SpiSetDeskWallpaper = 0x0014;
    private const uint SpifUpdateIniFile = 0x0001;
    private const uint SpifSendChange = 0x0002;

    private readonly string _wallpaperDirectory;
    private bool _useAlternateSlot;

    /// <summary>
    /// 規定の保存先（%LocalAppData%\StarryDesktop\wallpapers）を使用するインスタンスを生成します。
    /// </summary>
    public WindowsWallpaperService()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _wallpaperDirectory = Path.Combine(localAppData, "StarryDesktop", "wallpapers");
    }

    /// <summary>
    /// 次に書き込む壁紙ファイルパスを交互に切り替えて返します。
    /// Windows側が同一パスの再設定をキャッシュ無視する現象を防ぐため、2ファイル（A/B）を交互に使用します。
    /// </summary>
    public string AllocateNextWallpaperPath()
    {
        Directory.CreateDirectory(_wallpaperDirectory);
        _useAlternateSlot = !_useAlternateSlot;
        string fileName = _useAlternateSlot ? "starry_a.png" : "starry_b.png";
        return Path.Combine(_wallpaperDirectory, fileName);
    }

    /// <summary>
    /// 指定された画像ファイルをデスクトップ壁紙として適用します。
    /// </summary>
    public void ApplyWallpaper(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            throw new ArgumentException("Wallpaper path must not be empty.", nameof(imagePath));
        }

        string fullPath = Path.GetFullPath(imagePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Wallpaper image file was not found.", fullPath);
        }

        bool succeeded = SystemParametersInfoW(
            SpiSetDeskWallpaper,
            0,
            fullPath,
            SpifUpdateIniFile | SpifSendChange);

        if (!succeeded)
        {
            int win32Error = Marshal.GetLastWin32Error();
            throw new InvalidOperationException($"SystemParametersInfoW failed with Win32 error code {win32Error}.");
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(
        uint uiAction,
        uint uiParam,
        string pvParam,
        uint fWinIni);
}
