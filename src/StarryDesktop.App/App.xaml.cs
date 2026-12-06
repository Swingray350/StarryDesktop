#nullable enable

using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StarryDesktop.App.Services;
using StarryDesktop.App.Views;
using StarryDesktop.Core.Settings;
using StarryDesktop.Rendering;
using DrawingColor = System.Drawing.Color;
using DrawingPen = System.Drawing.Pen;
using WinForms = System.Windows.Forms;

namespace StarryDesktop.App;

/// <summary>
/// システムトレイ常駐と定期壁紙更新を管理するアプリケーションのエントリポイントです。
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = "StarryDesktop_SingleInstance_Mutex";
    private const string ShowSettingsEventName = "StarryDesktop_ShowSettings_Event";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showSettingsEvent;
    private ManualResetEventSlim? _shutdownEvent;
    private WallpaperController? _controller;
    private SettingsWindow? _settingsWindow;
    private WinForms.NotifyIcon? _notifyIcon;
    private WinForms.ToolStripMenuItem? _constellationToggleItem;
    private WinForms.ToolStripMenuItem? _constellationNamesToggleItem;
    private WinForms.ToolStripMenuItem? _milkyWayToggleItem;
    private WinForms.ToolStripMenuItem? _moonToggleItem;
    private WinForms.ToolStripMenuItem? _planetsToggleItem;
    private Icon? _trayIcon;
    private ImageSource? _windowIcon;
    private bool _hasShownTrayTip;
    private bool _isExiting;

    /// <summary>
    /// 例外保護の登録、多重起動時の再表示IPC、コントローラ初期化、タスクトレイ構築を行います。
    /// </summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        RegisterGlobalExceptionHandlers();
        base.OnStartup(e);

        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            // 既に常駐中のプロセスがあれば設定ウィンドウを前面に表示するよう通知して静かに終了する
            if (EventWaitHandle.TryOpenExisting(ShowSettingsEventName, out EventWaitHandle? existingEvent))
            {
                using (existingEvent)
                {
                    existingEvent.Set();
                }
            }
            else
            {
                MessageBox.Show(
                    "StarryDesktop は既に起動しています。",
                    "StarryDesktop",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            Shutdown();
            return;
        }

        _showSettingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsEventName);
        _shutdownEvent = new ManualResetEventSlim(false);
        StartShowSettingsListener();

        var settingsStore = new SettingsStore();
        var wallpaperService = new WindowsWallpaperService();
        var renderer = new SkyRenderer();

        _controller = new WallpaperController(settingsStore, wallpaperService, renderer);
        _controller.StatusChanged += Controller_StatusChanged;

        // 既存ユーザーの手動設定を上書きしないよう、設定ファイル未作成の初回起動時のみ自動起動を既定ONにし初期設定を保存する
        if (_controller.IsFirstLaunch)
        {
            try
            {
                StartupRegistrationService.SetStartupEnabled(true);
            }
            catch (Exception ex)
            {
                AppLogger.LogError("Failed to enable default startup registration on first launch", ex);
            }

            try
            {
                settingsStore.Save(_controller.CurrentSettings);
            }
            catch (Exception ex)
            {
                AppLogger.LogError("Failed to save initial settings on first launch", ex);
            }
        }

        InitializeTrayIcon();
        _controller.Start();
        AppLogger.LogInfo("Application started.");

        // --minimized 指定がない通常起動時は、毎回設定ウィンドウを表示して操作しやすくする
        bool startMinimized = Array.Exists(
            e.Args,
            arg => string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase));
        if (!startMinimized)
        {
            ShowSettingsWindow();
        }
    }

    /// <summary>
    /// 常駐リソースを安全に解放します。
    /// </summary>
    protected override void OnExit(ExitEventArgs e)
    {
        AppLogger.LogInfo("Application exiting.");

        _shutdownEvent?.Set();

        if (_settingsWindow is not null)
        {
            _settingsWindow.Closed -= SettingsWindow_Closed;
        }

        if (_controller is not null)
        {
            _controller.StatusChanged -= Controller_StatusChanged;
            _controller.Dispose();
        }

        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }

        _trayIcon?.Dispose();
        _showSettingsEvent?.Dispose();
        _shutdownEvent?.Dispose();

        if (_instanceMutex is not null)
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // 所有していない場合は無視する
            }
            _instanceMutex.Dispose();
        }

        base.OnExit(e);
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            AppLogger.LogError("DispatcherUnhandledException", args.Exception);
            // UIスレッド上の予期しない例外で常駐プロセスが即死しないよう保護する
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            AppLogger.LogError("AppDomain.UnhandledException", args.ExceptionObject as Exception);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLogger.LogError("TaskScheduler.UnobservedTaskException", args.Exception);
            args.SetObserved();
        };
    }

    private void StartShowSettingsListener()
    {
        if (_showSettingsEvent is null || _shutdownEvent is null)
        {
            return;
        }

        WaitHandle[] handles = [_showSettingsEvent, _shutdownEvent.WaitHandle];
        var listenerThread = new Thread(() =>
        {
            try
            {
                while (true)
                {
                    int signaledIndex = WaitHandle.WaitAny(handles);
                    if (signaledIndex == 0)
                    {
                        Dispatcher.InvokeAsync(ShowSettingsWindow);
                    }
                    else
                    {
                        break;
                    }
                }
            }
            catch (ObjectDisposedException)
            {
                // 終了処理による破棄時は正常終了する
            }
            catch (Exception ex)
            {
                AppLogger.LogError("ShowSettingsListener failed", ex);
            }
        })
        {
            IsBackground = true,
            Name = "StarryDesktop_ShowSettingsListener"
        };

        listenerThread.Start();
    }

    private void InitializeTrayIcon()
    {
        byte[] iconPngBytes = CreateStarryIconPngBytes();
        _trayIcon = CreateIconFromPngBytes(iconPngBytes);
        _windowIcon = CreateWpfImageSourceFromPngBytes(iconPngBytes);

        var menu = new WinForms.ContextMenuStrip();

        var updateNowItem = new WinForms.ToolStripMenuItem("今すぐ星空を更新");
        updateNowItem.Click += async (_, _) =>
        {
            try
            {
                if (_controller is not null)
                {
                    await _controller.UpdateWallpaperNowAsync();
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogError("Tray updateNowItem click failed", ex);
            }
        };

        _constellationToggleItem = CreateToggleMenuItem(
            "星座線を表示",
            _controller?.CurrentSettings.ShowConstellationLines ?? true,
            (controller, enabled) => controller.SetConstellationLinesEnabledAsync(enabled),
            "Tray constellationToggleItem click failed");

        _constellationNamesToggleItem = CreateToggleMenuItem(
            "星座名・惑星名を表示",
            _controller?.CurrentSettings.ShowConstellationNames ?? true,
            (controller, enabled) => controller.SetConstellationNamesEnabledAsync(enabled),
            "Tray constellationNamesToggleItem click failed");

        _milkyWayToggleItem = CreateToggleMenuItem(
            "天の川を表示",
            _controller?.CurrentSettings.ShowMilkyWay ?? true,
            (controller, enabled) => controller.SetMilkyWayEnabledAsync(enabled),
            "Tray milkyWayToggleItem click failed");

        _moonToggleItem = CreateToggleMenuItem(
            "月を表示",
            _controller?.CurrentSettings.ShowMoon ?? true,
            (controller, enabled) => controller.SetMoonEnabledAsync(enabled),
            "Tray moonToggleItem click failed");

        _planetsToggleItem = CreateToggleMenuItem(
            "惑星を表示",
            _controller?.CurrentSettings.ShowPlanets ?? true,
            (controller, enabled) => controller.SetPlanetsEnabledAsync(enabled),
            "Tray planetsToggleItem click failed");

        var openSettingsItem = new WinForms.ToolStripMenuItem("設定を開く...");
        openSettingsItem.Click += (_, _) => ShowSettingsWindow();

        var exitItem = new WinForms.ToolStripMenuItem("終了");
        exitItem.Click += (_, _) => ExitApplication();

        menu.Items.Add(updateNowItem);
        menu.Items.Add(_constellationToggleItem);
        menu.Items.Add(_constellationNamesToggleItem);
        menu.Items.Add(_milkyWayToggleItem);
        menu.Items.Add(_moonToggleItem);
        menu.Items.Add(_planetsToggleItem);
        menu.Items.Add(openSettingsItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _trayIcon,
            Text = "StarryDesktop - 疑似星空壁紙",
            ContextMenuStrip = menu,
            Visible = true
        };

        // 左クリック1回またはダブルクリックのどちらでも設定画面を開けるようにする
        _notifyIcon.MouseClick += (_, args) =>
        {
            if (args.Button == WinForms.MouseButtons.Left)
            {
                ShowSettingsWindow();
            }
        };
        _notifyIcon.DoubleClick += (_, _) => ShowSettingsWindow();
    }

    private WinForms.ToolStripMenuItem CreateToggleMenuItem(
        string text,
        bool initialChecked,
        Func<WallpaperController, bool, Task<WallpaperStatusSnapshot>> applyAsync,
        string errorContext)
    {
        var item = new WinForms.ToolStripMenuItem(text)
        {
            CheckOnClick = true,
            Checked = initialChecked
        };
        item.Click += async (_, _) =>
        {
            try
            {
                if (_controller is null)
                {
                    return;
                }

                await applyAsync(_controller, item.Checked);

                if (_settingsWindow is not null && _settingsWindow.IsVisible)
                {
                    _settingsWindow.SyncFromController();
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogError(errorContext, ex);
            }
        };
        return item;
    }

    private void Controller_StatusChanged(object? sender, WallpaperStatusSnapshot status)
    {
        if (!string.IsNullOrEmpty(status.LastErrorMessage))
        {
            AppLogger.LogInfo($"Wallpaper update reported error: {status.LastErrorMessage}");
        }

        Dispatcher.InvokeAsync(() =>
        {
            if (_controller is not null)
            {
                AppSettings current = _controller.CurrentSettings;
                if (_constellationToggleItem is not null)
                {
                    _constellationToggleItem.Checked = current.ShowConstellationLines;
                }
                if (_constellationNamesToggleItem is not null)
                {
                    _constellationNamesToggleItem.Checked = current.ShowConstellationNames;
                }
                if (_milkyWayToggleItem is not null)
                {
                    _milkyWayToggleItem.Checked = current.ShowMilkyWay;
                }
                if (_moonToggleItem is not null)
                {
                    _moonToggleItem.Checked = current.ShowMoon;
                }
                if (_planetsToggleItem is not null)
                {
                    _planetsToggleItem.Checked = current.ShowPlanets;
                }
            }

            if (_notifyIcon is not null)
            {
                _notifyIcon.Text = status.LastUpdatedLocalTime is { } dt
                    ? $"StarryDesktop (更新: {dt:HH:mm})"
                    : "StarryDesktop - 疑似星空壁紙";
            }
        });
    }

    private void ShowSettingsWindow()
    {
        if (_controller is null)
        {
            return;
        }

        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_controller);
            if (_windowIcon is not null)
            {
                _settingsWindow.Icon = _windowIcon;
            }
            _settingsWindow.Closed += SettingsWindow_Closed;
        }
        else
        {
            _settingsWindow.SyncFromController();
        }

        _settingsWindow.BringToFront();
    }

    private void SettingsWindow_Closed(object? sender, EventArgs e)
    {
        if (sender is SettingsWindow window)
        {
            window.Closed -= SettingsWindow_Closed;
        }

        _settingsWindow = null;

        if (_isExiting)
        {
            return;
        }

        if (!_hasShownTrayTip && _notifyIcon is not null)
        {
            _hasShownTrayTip = true;
            _notifyIcon.ShowBalloonTip(
                3000,
                "StarryDesktop",
                "タスクトレイに常駐しています。アイコンをクリックするかアプリを再度開くと設定画面を表示できます。",
                WinForms.ToolTipIcon.Info);
        }

        // WPF側のウィンドウ破棄完了後に、プレビュー画像やUIツリーの未使用メモリを即座にOSへ返却する
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, ReleaseMemoryAfterWindowClosed);
    }

    private void ReleaseMemoryAfterWindowClosed()
    {
        _ = Task.Run(() =>
        {
            try
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

                using Process currentProcess = Process.GetCurrentProcess();
                SetProcessWorkingSetSize(currentProcess.Handle, new IntPtr(-1), new IntPtr(-1));
            }
            catch (Exception ex)
            {
                AppLogger.LogError("ReleaseMemoryAfterWindowClosed failed", ex);
            }
        });
    }

    private void ExitApplication()
    {
        _isExiting = true;
        _settingsWindow?.Close();
        Shutdown();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(
        IntPtr hProcess,
        IntPtr dwMinimumWorkingSetSize,
        IntPtr dwMaximumWorkingSetSize);

    private static byte[] CreateStarryIconPngBytes()
    {
        using var bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(DrawingColor.Transparent);

            using var bgBrush = new SolidBrush(DrawingColor.FromArgb(255, 11, 20, 42));
            g.FillEllipse(bgBrush, 1, 1, 30, 30);

            using var borderPen = new DrawingPen(DrawingColor.FromArgb(200, 95, 148, 255), 1.5f);
            g.DrawEllipse(borderPen, 1.5f, 1.5f, 29f, 29f);

            // 中央の4芒星を描画する
            PointF[] starPoints =
            [
                new(16f, 5f),
                new(18.5f, 13.5f),
                new(27f, 16f),
                new(18.5f, 18.5f),
                new(16f, 27f),
                new(13.5f, 18.5f),
                new(5f, 16f),
                new(13.5f, 13.5f)
            ];

            using var starBrush = new SolidBrush(DrawingColor.FromArgb(255, 240, 246, 255));
            g.FillPolygon(starBrush, starPoints);
        }

        using var pngStream = new MemoryStream();
        bmp.Save(pngStream, ImageFormat.Png);
        return pngStream.ToArray();
    }

    private static Icon CreateIconFromPngBytes(byte[] pngBytes)
    {
        // GetHicon 経由の非マネージハンドル依存を避けるため、標準の PNG 格納型 ICO コンテナを直接構築する
        using var icoStream = new MemoryStream(22 + pngBytes.Length);
        using (var writer = new BinaryWriter(icoStream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            // ICONDIR ヘッダ (6 bytes)
            writer.Write((ushort)0); // Reserved
            writer.Write((ushort)1); // Type: 1 = Icon
            writer.Write((ushort)1); // Count: 1 image

            // ICONDIRENTRY (16 bytes)
            writer.Write((byte)32);  // Width (32px)
            writer.Write((byte)32);  // Height (32px)
            writer.Write((byte)0);   // ColorCount
            writer.Write((byte)0);   // Reserved
            writer.Write((ushort)1); // Planes
            writer.Write((ushort)32);// BitCount (32bpp)
            writer.Write((uint)pngBytes.Length); // BytesInRes
            writer.Write((uint)22);              // ImageOffset (6 + 16)

            writer.Write(pngBytes);
        }

        icoStream.Position = 0;
        return new Icon(icoStream);
    }

    private static ImageSource CreateWpfImageSourceFromPngBytes(byte[] pngBytes)
    {
        using var stream = new MemoryStream(pngBytes);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}
