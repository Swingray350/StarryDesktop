#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace StarryDesktop.App.Services;

/// <summary>
/// 生成した星空PNG画像を Windows デスクトップ壁紙として適用するサービスです。
/// Windows 8以降の標準 COM API（IDesktopWallpaper）を優先使用し、失敗時は SystemParametersInfoW へフォールバックします。
/// </summary>
public sealed class WindowsWallpaperService
{
    private const uint SpiSetDeskWallpaper = 0x0014;
    private const uint SpifUpdateIniFile = 0x0001;
    private const uint SpifSendChange = 0x0002;

    private static readonly Guid ClsidDesktopWallpaper = new("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD");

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
    /// まず IDesktopWallpaper を試み、失敗した場合は従来の SystemParametersInfoW へフォールバックします。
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

        if (TryApplyWithDesktopWallpaper(fullPath))
        {
            return;
        }

        ApplyWithSystemParametersInfo(fullPath);
    }

    private static bool TryApplyWithDesktopWallpaper(string fullPath)
    {
        try
        {
            // Shell COM を安定して呼び出すため、呼び出し元が MTA の場合は STA スレッド上で実行する
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            {
                InvokeDesktopWallpaperCom(fullPath);
                return true;
            }

            Exception? workerException = null;
            var staThread = new Thread(() =>
            {
                try
                {
                    InvokeDesktopWallpaperCom(fullPath);
                }
                catch (Exception ex)
                {
                    workerException = ex;
                }
            })
            {
                IsBackground = true,
                Name = "StarryDesktop_DesktopWallpaperCom"
            };

            staThread.SetApartmentState(ApartmentState.STA);
            staThread.Start();
            staThread.Join();

            if (workerException is not null)
            {
                AppLogger.LogError("IDesktopWallpaper.SetWallpaper failed, falling back to SystemParametersInfoW", workerException);
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("IDesktopWallpaper initialization failed, falling back to SystemParametersInfoW", ex);
            return false;
        }
    }

    private static void InvokeDesktopWallpaperCom(string fullPath)
    {
        Type? comType = Type.GetTypeFromCLSID(ClsidDesktopWallpaper);
        if (comType is null)
        {
            throw new InvalidOperationException("Failed to resolve CLSID_DesktopWallpaper COM type.");
        }

        object? instance = Activator.CreateInstance(comType);
        if (instance is not IDesktopWallpaper desktopWallpaper)
        {
            throw new InvalidOperationException("Created COM instance does not implement IDesktopWallpaper.");
        }

        try
        {
            // monitorID に null を渡すことで全モニターへ壁紙を一括適用する
            desktopWallpaper.SetWallpaper(null, fullPath);
        }
        finally
        {
            Marshal.FinalReleaseComObject(instance);
        }
    }

    private static void ApplyWithSystemParametersInfo(string fullPath)
    {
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

    [ComImport]
    [Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        // shobjidl_core.h の先頭メソッド（SetWallpaper）のみを宣言する
        void SetWallpaper(
            [MarshalAs(UnmanagedType.LPWStr)] string? monitorID,
            [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(
        uint uiAction,
        uint uiParam,
        string pvParam,
        uint fWinIni);
}
