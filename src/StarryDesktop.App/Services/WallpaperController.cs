#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using StarryDesktop.Core.Astronomy;
using StarryDesktop.Core.Data;
using StarryDesktop.Core.Settings;
using StarryDesktop.Rendering;

namespace StarryDesktop.App.Services;

/// <summary>
/// 壁紙生成の最新ステータス情報です。
/// </summary>
public sealed record WallpaperStatusSnapshot(
    DateTimeOffset? LastUpdatedLocalTime,
    int Width,
    int Height,
    int VisibleStarsCount,
    int DrawnConstellationSegmentsCount,
    string? LastErrorMessage,
    int DrawnConstellationNamesCount = 0,
    bool MoonDrawn = false,
    int DrawnPlanetsCount = 0,
    int MonitorCount = 1);

/// <summary>
/// 定期タイマーによる星空壁紙の自動生成・適用、設定変更の保存、およびプレビュー生成を統括するコントローラです。
/// </summary>
public sealed class WallpaperController : IDisposable
{
    private readonly SettingsStore _settingsStore;
    private readonly WindowsWallpaperService _wallpaperService;
    private readonly SkyRenderer _renderer;
    private readonly Lazy<StarCatalog> _catalog;
    private readonly SemaphoreSlim _updateLock = new(1, 1);
    private readonly object _stateSync = new();

    private AppSettings _currentSettings;
    private Timer? _timer;
    private WallpaperStatusSnapshot _lastStatus;
    private CancellationTokenSource? _displayChangeCts;
    private bool _powerEventsSubscribed;
    private bool _displayEventsSubscribed;
    private bool _disposed;

    /// <summary>
    /// 初回起動時に設定ファイルが存在しなかったかどうか。
    /// </summary>
    public bool IsFirstLaunch { get; }

    /// <summary>
    /// 現在の設定のスナップショットを取得します。
    /// </summary>
    public AppSettings CurrentSettings
    {
        get
        {
            lock (_stateSync)
            {
                return _currentSettings.Clone();
            }
        }
    }

    /// <summary>
    /// 最新の壁紙更新ステータスを取得します。
    /// </summary>
    public WallpaperStatusSnapshot LastStatus
    {
        get
        {
            lock (_stateSync)
            {
                return _lastStatus;
            }
        }
    }

    /// <summary>
    /// 壁紙更新または設定変更が完了した際に通知されます。
    /// </summary>
    public event EventHandler<WallpaperStatusSnapshot>? StatusChanged;

    /// <summary>
    /// 必要なストアとサービスを受け取り、コントローラを初期化します。
    /// </summary>
    public WallpaperController(
        SettingsStore settingsStore,
        WindowsWallpaperService wallpaperService,
        SkyRenderer renderer)
    {
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _wallpaperService = wallpaperService ?? throw new ArgumentNullException(nameof(wallpaperService));
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        _catalog = new Lazy<StarCatalog>(StarCatalogLoader.LoadDefault, LazyThreadSafetyMode.ExecutionAndPublication);

        IsFirstLaunch = !_settingsStore.Exists;
        _currentSettings = _settingsStore.Load();

        (int w, int h) = DisplayInfoService.GetPrimaryMonitorResolution();
        _lastStatus = new WallpaperStatusSnapshot(null, w, h, 0, 0, null);
    }

    /// <summary>
    /// 定期更新タイマー・電源イベント・ディスプレイ構成変更監視を開始し、初回の壁紙更新をバックグラウンドで実行します。
    /// </summary>
    public void Start()
    {
        ThrowIfDisposed();

        if (!_powerEventsSubscribed)
        {
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            _powerEventsSubscribed = true;
        }

        if (!_displayEventsSubscribed)
        {
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            _displayEventsSubscribed = true;
        }

        RestartTimer();
        _ = UpdateWallpaperNowAsync();
    }

    /// <summary>
    /// 接続中のアクティブなモニター一覧（左→右、上→下順）を取得します。
    /// </summary>
    public IReadOnlyList<MonitorDescriptor> GetActiveMonitors()
    {
        ThrowIfDisposed();
        return _wallpaperService.GetActiveMonitors()
            .OrderBy(m => m.Left)
            .ThenBy(m => m.Top)
            .ToList();
    }

    /// <summary>
    /// 現在の設定と現在時刻で直ちに星空壁紙を生成し、接続中の全モニターへ適用します。
    /// </summary>
    public async Task<WallpaperStatusSnapshot> UpdateWallpaperNowAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _updateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            AppSettings snapshot = CurrentSettings;

            WallpaperStatusSnapshot newStatus = await Task.Run(() =>
            {
                StarCatalog catalog = _catalog.Value;
                IReadOnlyList<MonitorDescriptor> monitors = _wallpaperService.GetActiveMonitors();
                IReadOnlyList<MonitorViewPlan> plans = MonitorLayoutCalculator.BuildViewPlans(
                    monitors,
                    snapshot.ViewAzimuthDeg,
                    snapshot.ViewAltitudeDeg,
                    snapshot.FieldOfViewDeg,
                    snapshot.GetResolvedMultiMonitorMode(),
                    snapshot.BuildPerMonitorViewMap());

                IReadOnlyList<string> paths = _wallpaperService.AllocateNextWallpaperPaths(plans.Count);
                DateTimeOffset observationUtc = DateTimeOffset.UtcNow;

                var assignments = new List<(string? MonitorId, string ImagePath)>(plans.Count);
                int maxStars = 0;
                int totalSegments = 0;
                int totalNames = 0;
                bool anyMoonDrawn = false;
                int maxPlanets = 0;

                for (int i = 0; i < plans.Count; i++)
                {
                    MonitorViewPlan plan = plans[i];
                    SkyRenderOptions options = SkyRenderOptions.FromSettings(
                        snapshot,
                        plan.Monitor.Width,
                        plan.Monitor.Height,
                        observationUtc) with
                    {
                        ViewAzimuthDeg = plan.ViewAzimuthDeg,
                        ViewAltitudeDeg = plan.ViewAltitudeDeg,
                        FocalLengthPxOverride = plan.FocalLengthPx,
                        PrincipalXOverride = plan.PrincipalX,
                        PrincipalYOverride = plan.PrincipalY,
                        ReferenceShortEdgePxOverride = plan.ReferenceShortEdgePx,
                        RenderScaleOverride = plan.RenderScaleOverride
                    };

                    SkyRenderResult result = _renderer.RenderToFile(catalog, options, paths[i]);
                    maxStars = Math.Max(maxStars, result.VisibleStarsCount);
                    totalSegments += result.DrawnConstellationSegmentsCount;
                    totalNames += result.DrawnConstellationNamesCount;
                    anyMoonDrawn |= result.MoonDrawn;
                    maxPlanets = Math.Max(maxPlanets, result.DrawnPlanetsCount);

                    string? targetMonitorId = string.IsNullOrWhiteSpace(plan.Monitor.MonitorId)
                        ? null
                        : plan.Monitor.MonitorId;
                    assignments.Add((targetMonitorId, paths[i]));
                }

                _wallpaperService.ApplyWallpapers(assignments);

                MonitorDescriptor primary = plans[0].Monitor;
                return new WallpaperStatusSnapshot(
                    DateTimeOffset.Now,
                    primary.Width,
                    primary.Height,
                    maxStars,
                    totalSegments,
                    null,
                    totalNames,
                    anyMoonDrawn,
                    maxPlanets,
                    plans.Count);
            }, cancellationToken).ConfigureAwait(false);

            UpdateStatus(newStatus);
            return newStatus;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WallpaperStatusSnapshot errorStatus;
            lock (_stateSync)
            {
                errorStatus = _lastStatus with
                {
                    LastErrorMessage = ex.Message
                };
            }

            UpdateStatus(errorStatus);
            return errorStatus;
        }
        finally
        {
            _updateLock.Release();
        }
    }

    /// <summary>
    /// 新しい設定を保存し、タイマー間隔を再設定した上で、必要に応じて直ちに壁紙を再生成します。
    /// </summary>
    public async Task<WallpaperStatusSnapshot> ApplySettingsAsync(
        AppSettings newSettings,
        bool updateWallpaperImmediately = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(newSettings);
        ThrowIfDisposed();

        AppSettings normalized = newSettings.Clone();
        normalized.Normalize();

        lock (_stateSync)
        {
            _currentSettings = normalized;
        }

        _settingsStore.Save(normalized);
        RestartTimer();

        if (updateWallpaperImmediately)
        {
            return await UpdateWallpaperNowAsync(cancellationToken).ConfigureAwait(false);
        }

        return LastStatus;
    }

    /// <summary>
    /// 現在の設定における星座線表示フラグを反転（または指定値に変更）し、保存して直ちに壁紙を再生成します。
    /// </summary>
    public Task<WallpaperStatusSnapshot> SetConstellationLinesEnabledAsync(
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        AppSettings updated = CurrentSettings;
        updated.ShowConstellationLines = enabled;
        return ApplySettingsAsync(updated, updateWallpaperImmediately: true, cancellationToken);
    }

    /// <summary>
    /// 現在の設定における星座名表示フラグを指定値に変更し、保存して直ちに壁紙を再生成します。
    /// </summary>
    public Task<WallpaperStatusSnapshot> SetConstellationNamesEnabledAsync(
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        AppSettings updated = CurrentSettings;
        updated.ShowConstellationNames = enabled;
        return ApplySettingsAsync(updated, updateWallpaperImmediately: true, cancellationToken);
    }

    /// <summary>
    /// 現在の設定における天の川表示フラグを指定値に変更し、保存して直ちに壁紙を再生成します。
    /// </summary>
    public Task<WallpaperStatusSnapshot> SetMilkyWayEnabledAsync(
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        AppSettings updated = CurrentSettings;
        updated.ShowMilkyWay = enabled;
        return ApplySettingsAsync(updated, updateWallpaperImmediately: true, cancellationToken);
    }

    /// <summary>
    /// 現在の設定における月表示フラグを指定値に変更し、保存して直ちに壁紙を再生成します。
    /// </summary>
    public Task<WallpaperStatusSnapshot> SetMoonEnabledAsync(
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        AppSettings updated = CurrentSettings;
        updated.ShowMoon = enabled;
        return ApplySettingsAsync(updated, updateWallpaperImmediately: true, cancellationToken);
    }

    /// <summary>
    /// 現在の設定における惑星表示フラグを指定値に変更し、保存して直ちに壁紙を再生成します。
    /// </summary>
    public Task<WallpaperStatusSnapshot> SetPlanetsEnabledAsync(
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        AppSettings updated = CurrentSettings;
        updated.ShowPlanets = enabled;
        return ApplySettingsAsync(updated, updateWallpaperImmediately: true, cancellationToken);
    }

    /// <summary>
    /// 指定された設定を使って壁紙を変更せずメモリ上でプレビュー画像を生成します。
    /// </summary>
    public Task<SkyRenderResult> GeneratePreviewAsync(
        AppSettings previewSettings,
        int width,
        int height,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(previewSettings);
        ThrowIfDisposed();

        AppSettings normalized = previewSettings.Clone();
        normalized.Normalize();

        return Task.Run(() =>
        {
            StarCatalog catalog = _catalog.Value;
            SkyRenderOptions options = SkyRenderOptions.FromSettings(
                normalized,
                width,
                height,
                DateTimeOffset.UtcNow);
            return _renderer.Render(catalog, options);
        }, cancellationToken);
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume || _disposed)
        {
            return;
        }

        DateTimeOffset? lastUpdated = LastStatus.LastUpdatedLocalTime;
        int intervalMinutes = CurrentSettings.UpdateIntervalMinutes;

        if (lastUpdated is null || (DateTimeOffset.Now - lastUpdated.Value).TotalMinutes >= intervalMinutes)
        {
            AppLogger.LogInfo("System resumed from sleep; scheduling wallpaper refresh.");
            _ = Task.Run(async () =>
            {
                try
                {
                    // 復帰直後はディスプレイ構成と Explorer が安定するまで少し待機する
                    await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                    if (_disposed)
                    {
                        return;
                    }

                    RestartTimer();
                    await UpdateWallpaperNowAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    AppLogger.LogError("Resume wallpaper refresh failed", ex);
                }
            });
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        CancellationToken token;
        lock (_stateSync)
        {
            if (_disposed)
            {
                return;
            }

            _displayChangeCts?.Cancel();
            _displayChangeCts?.Dispose();
            _displayChangeCts = new CancellationTokenSource();
            token = _displayChangeCts.Token;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                // ディスプレイ設定変更イベントは連続発火するため2秒間デバウンスして安定後に再描画する
                await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
                if (_disposed || token.IsCancellationRequested)
                {
                    return;
                }

                AppLogger.LogInfo("Display configuration changed; refreshing multi-monitor wallpaper.");
                await UpdateWallpaperNowAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 後続の変更イベントまたは終了によるキャンセルは正常動作
            }
            catch (Exception ex)
            {
                AppLogger.LogError("DisplaySettingsChanged wallpaper refresh failed", ex);
            }
        });
    }

    private void RestartTimer()
    {
        int intervalMinutes;
        lock (_stateSync)
        {
            intervalMinutes = _currentSettings.UpdateIntervalMinutes;
        }

        TimeSpan period = TimeSpan.FromMinutes(Math.Clamp(intervalMinutes, 5, 180));
        _timer?.Dispose();
        _timer = new Timer(_ => _ = UpdateWallpaperNowAsync(), null, period, period);
    }

    private void UpdateStatus(WallpaperStatusSnapshot status)
    {
        lock (_stateSync)
        {
            _lastStatus = status;
        }

        StatusChanged?.Invoke(this, status);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    /// <summary>
    /// タイマー・電源イベント購読および同期オブジェクトを解放します。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_powerEventsSubscribed)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _powerEventsSubscribed = false;
        }

        if (_displayEventsSubscribed)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _displayEventsSubscribed = false;
        }

        lock (_stateSync)
        {
            _displayChangeCts?.Cancel();
            _displayChangeCts?.Dispose();
            _displayChangeCts = null;
        }

        _timer?.Dispose();
        _timer = null;
        _updateLock.Dispose();
    }
}
