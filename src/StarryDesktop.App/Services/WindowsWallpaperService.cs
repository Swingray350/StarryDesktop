#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using StarryDesktop.Core.Astronomy;

namespace StarryDesktop.App.Services;

/// <summary>
/// 生成した星空PNG画像を Windows デスクトップ壁紙として適用し、マルチモニター情報を取得するサービスです。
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
    /// 接続中のアクティブなモニター一覧（ID・仮想デスクトップ座標・物理解像度）を取得します。
    /// 取得に失敗した場合はプライマリモニターの単一構成へフォールバックします。
    /// </summary>
    public IReadOnlyList<MonitorDescriptor> GetActiveMonitors()
    {
        try
        {
            IReadOnlyList<MonitorDescriptor> monitors = ExecuteOnStaThread(EnumerateMonitorsCom);
            if (monitors.Count > 0)
            {
                return monitors;
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("Failed to enumerate monitors via IDesktopWallpaper", ex);
        }

        (int w, int h) = DisplayInfoService.GetPrimaryMonitorResolution();
        return [new MonitorDescriptor(string.Empty, 0, 0, w, h)];
    }

    /// <summary>
    /// 単一モニター用に次に書き込む壁紙ファイルパスを交互に切り替えて返します。
    /// </summary>
    public string AllocateNextWallpaperPath()
    {
        return AllocateNextWallpaperPaths(1)[0];
    }

    /// <summary>
    /// モニター数分の出力壁紙ファイルパスを割り当てます。
    /// Windows側が同一パスの再設定をキャッシュ無視する現象を防ぐため、更新ごとにA/Bスロットを交互に切り替えます。
    /// </summary>
    public IReadOnlyList<string> AllocateNextWallpaperPaths(int monitorCount)
    {
        int count = Math.Max(1, monitorCount);
        Directory.CreateDirectory(_wallpaperDirectory);
        _useAlternateSlot = !_useAlternateSlot;
        string suffix = _useAlternateSlot ? "a" : "b";

        var paths = new string[count];
        for (int i = 0; i < count; i++)
        {
            paths[i] = Path.Combine(_wallpaperDirectory, $"starry_m{i}_{suffix}.png");
        }

        return paths;
    }

    /// <summary>
    /// 単一の画像ファイルを全モニターのデスクトップ壁紙として適用します。
    /// </summary>
    public void ApplyWallpaper(string imagePath)
    {
        ApplyWallpapers([(null, imagePath)]);
    }

    /// <summary>
    /// 各モニターに割り当てられた画像ファイルを一括でデスクトップ壁紙として適用します。
    /// </summary>
    public void ApplyWallpapers(IReadOnlyList<(string? MonitorId, string ImagePath)> assignments)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        if (assignments.Count == 0)
        {
            return;
        }

        var resolved = new List<(string? MonitorId, string FullPath)>(assignments.Count);
        foreach ((string? monitorId, string imagePath) in assignments)
        {
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                throw new ArgumentException("Wallpaper path must not be empty.", nameof(assignments));
            }

            string fullPath = Path.GetFullPath(imagePath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("Wallpaper image file was not found.", fullPath);
            }

            resolved.Add((string.IsNullOrWhiteSpace(monitorId) ? null : monitorId, fullPath));
        }

        try
        {
            ExecuteOnStaThread(() =>
            {
                InvokeSetWallpapersCom(resolved);
                return true;
            });
            return;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("IDesktopWallpaper.SetWallpaper failed, falling back to SystemParametersInfoW", ex);
        }

        ApplyWithSystemParametersInfo(resolved[0].FullPath);
    }

    private static T ExecuteOnStaThread<T>(Func<T> action)
    {
        // Shell COM を安定して呼び出すため、呼び出し元が MTA の場合は STA スレッド上で実行する
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            return action();
        }

        T? result = default;
        Exception? workerException = null;

        var staThread = new Thread(() =>
        {
            try
            {
                result = action();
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
            throw workerException;
        }

        return result!;
    }

    private static IReadOnlyList<MonitorDescriptor> EnumerateMonitorsCom()
    {
        (object instance, IDesktopWallpaper desktopWallpaper) = CreateDesktopWallpaperCom();
        try
        {
            uint count = desktopWallpaper.GetMonitorDevicePathCount();
            var list = new List<MonitorDescriptor>((int)count);

            for (uint i = 0; i < count; i++)
            {
                string monitorId = desktopWallpaper.GetMonitorDevicePathAt(i);
                if (string.IsNullOrWhiteSpace(monitorId))
                {
                    continue;
                }

                // 切断済み・無効モニターは GetMonitorRECT が失敗またはサイズ0になるため除外する
                int hr = desktopWallpaper.GetMonitorRECT(monitorId, out NativeRect rect);
                int width = rect.Right - rect.Left;
                int height = rect.Bottom - rect.Top;

                if (hr == 0 && width > 0 && height > 0)
                {
                    (double? physW, double? physH, string? displayName) = TryReadMonitorEdid(monitorId, width, height);
                    list.Add(new MonitorDescriptor(monitorId, rect.Left, rect.Top, width, height, physW, physH, displayName));
                }
            }

            return list;
        }
        finally
        {
            Marshal.FinalReleaseComObject(instance);
        }
    }

    private static (double? WidthMm, double? HeightMm, string? DisplayName) TryReadMonitorEdid(
        string monitorId,
        int pixelWidth,
        int pixelHeight)
    {
        try
        {
            if (!EdidParser.TryBuildRegistrySubKeyFromMonitorId(monitorId, out string subKeyPath))
            {
                return (null, null, null);
            }

            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(subKeyPath, writable: false);
            if (key?.GetValue("EDID") is not byte[] edidBytes)
            {
                return (null, null, null);
            }

            if (!EdidParser.TryParse(edidBytes, out EdidDisplayInfo info))
            {
                return (null, null, null);
            }

            (double? alignedW, double? alignedH) = EdidParser.AlignPhysicalOrientation(
                info.PhysicalWidthMm,
                info.PhysicalHeightMm,
                pixelWidth,
                pixelHeight);

            return (alignedW, alignedH, info.DisplayName);
        }
        catch (Exception ex)
        {
            AppLogger.LogError($"Failed to read EDID for monitor: {monitorId}", ex);
            return (null, null, null);
        }
    }

    private static void InvokeSetWallpapersCom(IReadOnlyList<(string? MonitorId, string FullPath)> assignments)
    {
        (object instance, IDesktopWallpaper desktopWallpaper) = CreateDesktopWallpaperCom();
        try
        {
            if (assignments.Count > 1)
            {
                // マルチモニター個別適用時に Windows 側の配置設定が「スパン」や「中央」のままだと
                // 各画面の星が拡大・ズレを起こすため、等倍表示の Fill（ページ幅に合わせる）を保証する
                try
                {
                    if (desktopWallpaper.GetPosition() != DesktopWallpaperPosition.Fill)
                    {
                        desktopWallpaper.SetPosition(DesktopWallpaperPosition.Fill);
                    }
                }
                catch (Exception ex)
                {
                    AppLogger.LogError("Failed to ensure IDesktopWallpaper position is Fill", ex);
                }
            }

            foreach ((string? monitorId, string fullPath) in assignments)
            {
                desktopWallpaper.SetWallpaper(monitorId, fullPath);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(instance);
        }
    }

    private static (object Instance, IDesktopWallpaper Interface) CreateDesktopWallpaperCom()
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

        return (instance, desktopWallpaper);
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

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private enum DesktopWallpaperPosition : uint
    {
        Center = 0,
        Tile = 1,
        Stretch = 2,
        Fit = 3,
        Fill = 4,
        Span = 5
    }

    [ComImport]
    [Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        // shobjidl_core.h の先頭9スロットの vtable 順を正確に一致させる
        void SetWallpaper(
            [MarshalAs(UnmanagedType.LPWStr)] string? monitorID,
            [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);

        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorID);

        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetMonitorDevicePathAt(uint monitorIndex);

        uint GetMonitorDevicePathCount();

        [PreserveSig]
        int GetMonitorRECT(
            [MarshalAs(UnmanagedType.LPWStr)] string monitorID,
            out NativeRect displayRect);

        void SetBackgroundColor(uint color);

        uint GetBackgroundColor();

        void SetPosition(DesktopWallpaperPosition position);

        DesktopWallpaperPosition GetPosition();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(
        uint uiAction,
        uint uiParam,
        string pvParam,
        uint fWinIni);
}
