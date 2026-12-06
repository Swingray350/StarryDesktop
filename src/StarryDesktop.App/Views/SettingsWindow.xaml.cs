#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using StarryDesktop.App.Services;
using StarryDesktop.Core.Astronomy;
using StarryDesktop.Core.Models;
using StarryDesktop.Core.Settings;
using StarryDesktop.Rendering;

namespace StarryDesktop.App.Views;

/// <summary>
/// 観測場所・視界・星座線表示・更新間隔を設定し、ライブプレビューを確認できる設定ウィンドウです。
/// </summary>
public partial class SettingsWindow : Window
{
    private sealed record IntervalOption(string Label, int Minutes);

    private static readonly IReadOnlyList<IntervalOption> IntervalOptions =
    [
        new("1分おき", 1),
        new("3分おき", 3),
        new("5分おき（推奨）", 5),
        new("10分おき", 10),
        new("15分おき", 15),
        new("30分おき", 30),
        new("60分おき", 60)
    ];

    private readonly WallpaperController _controller;
    private bool _isInitializingUi;
    private bool _isAdvancedMode;
    private CancellationTokenSource? _previewCts;
    private IReadOnlyList<MonitorDescriptor> _activeMonitors = [];
    private double _baseViewAzimuthDeg = 180.0;
    private double _baseViewAltitudeDeg = 50.0;
    private readonly Dictionary<string, (double AzimuthDeg, double AltitudeDeg)> _perMonitorDrafts =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// <see cref="WallpaperController"/> を受け取って設定ウィンドウを初期化します。
    /// </summary>
    public SettingsWindow(WallpaperController controller)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        InitializeComponent();

        PopulateDropdowns();
        LoadFromSettings(_controller.CurrentSettings);
        ApplySettingsViewMode(isAdvanced: false);
        UpdateStatusText(_controller.LastStatus);

        _controller.StatusChanged += Controller_StatusChanged;
        Loaded += SettingsWindow_Loaded;
    }

    /// <summary>
    /// 外部（トレイメニュー等）で設定が更新された際に画面表示を最新化します。
    /// </summary>
    public void SyncFromController()
    {
        LoadFromSettings(_controller.CurrentSettings);
        UpdateStatusText(_controller.LastStatus);
        _ = SchedulePreviewRenderAsync(immediate: true);
    }

    /// <summary>
    /// ウィンドウを表示して前面に引き上げます。
    /// </summary>
    public void BringToFront()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        // Windows のフォアグラウンド制限で他ウィンドウ背後に残るのを防ぐため一時的に最前面化を切り替える
        Topmost = true;
        Topmost = false;
        Focus();
    }

    /// <summary>
    /// ウィンドウが閉じられた直後にプレビュー画像・イベント購読・キャンセルトークンを破棄し、メモリを解放可能にします。
    /// </summary>
    protected override void OnClosed(EventArgs e)
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        _previewCts = null;

        PreviewImage.Source = null;
        _controller.StatusChanged -= Controller_StatusChanged;
        Loaded -= SettingsWindow_Loaded;

        base.OnClosed(e);
    }

    private void PopulateDropdowns()
    {
        _isInitializingUi = true;
        try
        {
            CityPresetComboBox.Items.Clear();
            CityPresetComboBox.Items.Add("カスタム座標");
            foreach (CityPreset preset in CityPresets.All)
            {
                CityPresetComboBox.Items.Add(preset.Name);
            }

            IntervalComboBox.Items.Clear();
            foreach (IntervalOption option in IntervalOptions)
            {
                IntervalComboBox.Items.Add(option.Label);
            }
        }
        finally
        {
            _isInitializingUi = false;
        }
    }

    private void LoadFromSettings(AppSettings settings)
    {
        _isInitializingUi = true;
        try
        {
            LatitudeTextBox.Text = settings.LatitudeDeg.ToString("F2", CultureInfo.InvariantCulture);
            LongitudeTextBox.Text = settings.LongitudeDeg.ToString("F2", CultureInfo.InvariantCulture);
            SelectMatchingCityPreset(settings.LatitudeDeg, settings.LongitudeDeg);

            _baseViewAzimuthDeg = Math.Round(settings.ViewAzimuthDeg);
            _baseViewAltitudeDeg = Math.Round(settings.ViewAltitudeDeg);
            FovSlider.Value = Math.Round(settings.FieldOfViewDeg);

            RefreshActiveMonitorsInfo();
            LoadPerMonitorDrafts(settings);

            MultiMonitorMode mode = settings.GetResolvedMultiMonitorMode();
            MultiMonitorModeComboBox.SelectedIndex = mode switch
            {
                MultiMonitorMode.SameView => 1,
                MultiMonitorMode.PerMonitor => 2,
                _ => 0
            };

            int preferredTargetIndex = Math.Max(0, TargetMonitorComboBox.SelectedIndex);
            RebuildTargetMonitorDropdown(preferredTargetIndex);
            SyncSlidersForCurrentMode();

            ShowConstellationsCheckBox.IsChecked = settings.ShowConstellationLines;
            ShowConstellationNamesCheckBox.IsChecked = settings.ShowConstellationNames;
            FamousOnlyCheckBox.IsChecked = settings.FamousConstellationsOnly;
            LineOpacitySlider.Value = settings.ConstellationLineOpacity;
            ShowMilkyWayCheckBox.IsChecked = settings.ShowMilkyWay;
            MilkyWayIntensitySlider.Value = settings.MilkyWayIntensity;
            ShowMoonCheckBox.IsChecked = settings.ShowMoon;
            ShowPlanetsCheckBox.IsChecked = settings.ShowPlanets;
            StarBrightnessSlider.Value = settings.StarBrightness;

            int intervalIdx = FindNearestIntervalIndex(settings.UpdateIntervalMinutes);
            IntervalComboBox.SelectedIndex = intervalIdx;
            RunAtStartupCheckBox.IsChecked = StartupRegistrationService.IsStartupEnabled();

            UpdateControlLabelsAndAvailability();
        }
        finally
        {
            _isInitializingUi = false;
        }
    }

    private void RefreshActiveMonitorsInfo()
    {
        _activeMonitors = _controller.GetActiveMonitors();
        if (_activeMonitors.Count == 0)
        {
            MonitorSummaryText.Text = "検出中: モニター情報を取得できませんでした";
            return;
        }

        if (_activeMonitors.Count == 1)
        {
            MonitorSummaryText.Text = $"検出中: 1台（{FormatMonitorSpec(_activeMonitors[0])}）";
            return;
        }

        var parts = new List<string>(_activeMonitors.Count);
        for (int i = 0; i < _activeMonitors.Count; i++)
        {
            string role = GetMonitorRoleLabel(i, _activeMonitors);
            parts.Add($"{role}: {FormatMonitorSpec(_activeMonitors[i])}");
        }

        MonitorSummaryText.Text = $"検出中: {_activeMonitors.Count}台（{string.Join(" / ", parts)}）";
    }

    private void LoadPerMonitorDrafts(AppSettings settings)
    {
        _perMonitorDrafts.Clear();
        foreach (MonitorViewOverride item in settings.PerMonitorViews)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.MonitorId))
            {
                continue;
            }

            _perMonitorDrafts[item.MonitorId.Trim()] = (
                Math.Round(AstroCalculator.NormalizeDegrees(item.ViewAzimuthDeg)),
                Math.Round(Math.Clamp(item.ViewAltitudeDeg, 5.0, 85.0)));
        }

        // 未登録の接続モニターには基準視界を初期値として割り当てる
        foreach (MonitorDescriptor monitor in _activeMonitors)
        {
            if (!string.IsNullOrWhiteSpace(monitor.MonitorId) && !_perMonitorDrafts.ContainsKey(monitor.MonitorId))
            {
                _perMonitorDrafts[monitor.MonitorId] = (_baseViewAzimuthDeg, _baseViewAltitudeDeg);
            }
        }
    }

    private void RebuildTargetMonitorDropdown(int preferredIndex)
    {
        TargetMonitorComboBox.Items.Clear();
        for (int i = 0; i < _activeMonitors.Count; i++)
        {
            TargetMonitorComboBox.Items.Add(FormatTargetMonitorDropdownLabel(i));
        }

        if (_activeMonitors.Count > 0)
        {
            TargetMonitorComboBox.SelectedIndex = Math.Clamp(preferredIndex, 0, _activeMonitors.Count - 1);
        }
    }

    private void UpdateTargetMonitorItemLabel(int index)
    {
        if (index < 0 || index >= _activeMonitors.Count || index >= TargetMonitorComboBox.Items.Count)
        {
            return;
        }

        bool prevInit = _isInitializingUi;
        _isInitializingUi = true;
        try
        {
            TargetMonitorComboBox.Items[index] = FormatTargetMonitorDropdownLabel(index);
            TargetMonitorComboBox.SelectedIndex = index;
        }
        finally
        {
            _isInitializingUi = prevInit;
        }
    }

    private string FormatTargetMonitorDropdownLabel(int index)
    {
        MonitorDescriptor m = _activeMonitors[index];
        string role = GetMonitorRoleLabel(index, _activeMonitors);
        string namePart = !string.IsNullOrWhiteSpace(m.DisplayName) ? $" - {m.DisplayName}" : string.Empty;
        (double az, _) = GetDraftForMonitor(m);
        return $"モニター{index + 1} ({role}){namePart} ({FormatMonitorSpec(m)}) [{FormatCardinalDirection(az)} {az:0}°]";
    }

    private (double AzimuthDeg, double AltitudeDeg) GetDraftForMonitor(MonitorDescriptor monitor)
    {
        if (!string.IsNullOrWhiteSpace(monitor.MonitorId) &&
            _perMonitorDrafts.TryGetValue(monitor.MonitorId, out (double AzimuthDeg, double AltitudeDeg) draft))
        {
            return draft;
        }

        return (_baseViewAzimuthDeg, _baseViewAltitudeDeg);
    }

    private void SyncSlidersForCurrentMode()
    {
        MultiMonitorMode mode = GetSelectedMultiMonitorMode();
        PerMonitorSelectorPanel.Visibility = mode == MultiMonitorMode.PerMonitor
            ? Visibility.Visible
            : Visibility.Collapsed;

        TargetMonitorComboBox.IsEnabled = _activeMonitors.Count > 0;

        if (mode == MultiMonitorMode.PerMonitor && GetSelectedTargetMonitor() is { } target)
        {
            (double az, double alt) = GetDraftForMonitor(target);
            AzimuthSlider.Value = az;
            AltitudeSlider.Value = alt;
        }
        else
        {
            AzimuthSlider.Value = _baseViewAzimuthDeg;
            AltitudeSlider.Value = _baseViewAltitudeDeg;
        }
    }

    private MultiMonitorMode GetSelectedMultiMonitorMode()
    {
        return MultiMonitorModeComboBox.SelectedIndex switch
        {
            1 => MultiMonitorMode.SameView,
            2 => MultiMonitorMode.PerMonitor,
            _ => MultiMonitorMode.Panorama
        };
    }

    private MonitorDescriptor? GetSelectedTargetMonitor()
    {
        int idx = TargetMonitorComboBox.SelectedIndex;
        return idx >= 0 && idx < _activeMonitors.Count ? _activeMonitors[idx] : null;
    }

    private static string FormatMonitorSpec(MonitorDescriptor monitor)
    {
        return monitor.DiagonalInches is { } inches
            ? $"{monitor.Width}×{monitor.Height}・{inches:F1}型"
            : $"{monitor.Width}×{monitor.Height}";
    }

    private static string GetMonitorRoleLabel(int index, IReadOnlyList<MonitorDescriptor> monitors)
    {
        if (monitors.Count == 2)
        {
            int dx = Math.Abs(monitors[1].Left - monitors[0].Left);
            int dy = Math.Abs(monitors[1].Top - monitors[0].Top);
            if (dx >= dy)
            {
                return index == 0 ? "左" : "右";
            }

            return index == 0 ? "上" : "下";
        }

        if (monitors.Count == 3)
        {
            int spanX = Math.Abs(monitors[2].Left - monitors[0].Left);
            int spanY = Math.Abs(monitors[2].Top - monitors[0].Top);
            if (spanX >= spanY)
            {
                return index switch
                {
                    0 => "左",
                    1 => "中央",
                    _ => "右"
                };
            }
        }

        return $"#{index + 1}";
    }

    private void SelectMatchingCityPreset(double lat, double lon)
    {
        for (int i = 0; i < CityPresets.All.Count; i++)
        {
            CityPreset preset = CityPresets.All[i];
            if (Math.Abs(preset.LatitudeDeg - lat) < 0.02 &&
                Math.Abs(preset.LongitudeDeg - lon) < 0.02)
            {
                CityPresetComboBox.SelectedIndex = i + 1;
                return;
            }
        }

        CityPresetComboBox.SelectedIndex = 0;
    }

    private static int FindNearestIntervalIndex(int minutes)
    {
        int bestIndex = 2; // 既定 5分
        int bestDiff = int.MaxValue;
        for (int i = 0; i < IntervalOptions.Count; i++)
        {
            int diff = Math.Abs(IntervalOptions[i].Minutes - minutes);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestIndex = i;
            }
        }

        return bestIndex;
    }

    private AppSettings BuildSettingsFromUi()
    {
        AppSettings settings = _controller.CurrentSettings;

        if (double.TryParse(LatitudeTextBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double lat))
        {
            settings.LatitudeDeg = lat;
        }

        if (double.TryParse(LongitudeTextBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
        {
            settings.LongitudeDeg = lon;
        }

        settings.ViewAzimuthDeg = _baseViewAzimuthDeg;
        settings.ViewAltitudeDeg = _baseViewAltitudeDeg;
        settings.FieldOfViewDeg = FovSlider.Value;

        MultiMonitorMode mode = GetSelectedMultiMonitorMode();
        settings.MultiMonitorMode = mode;
        settings.EnablePanoramaMultiMonitor = mode == MultiMonitorMode.Panorama;

        var perMonitorList = new List<MonitorViewOverride>(_perMonitorDrafts.Count);
        foreach ((string monitorId, (double az, double alt)) in _perMonitorDrafts)
        {
            if (string.IsNullOrWhiteSpace(monitorId))
            {
                continue;
            }

            perMonitorList.Add(new MonitorViewOverride
            {
                MonitorId = monitorId,
                ViewAzimuthDeg = az,
                ViewAltitudeDeg = alt
            });
        }
        settings.PerMonitorViews = perMonitorList;

        settings.ShowConstellationLines = ShowConstellationsCheckBox.IsChecked == true;
        settings.ShowConstellationNames = ShowConstellationNamesCheckBox.IsChecked == true;
        settings.FamousConstellationsOnly = FamousOnlyCheckBox.IsChecked == true;
        settings.ConstellationLineOpacity = LineOpacitySlider.Value;
        settings.ShowMilkyWay = ShowMilkyWayCheckBox.IsChecked == true;
        settings.MilkyWayIntensity = MilkyWayIntensitySlider.Value;
        settings.ShowMoon = ShowMoonCheckBox.IsChecked == true;
        settings.ShowPlanets = ShowPlanetsCheckBox.IsChecked == true;
        settings.StarBrightness = StarBrightnessSlider.Value;

        int intervalIdx = IntervalComboBox.SelectedIndex;
        if (intervalIdx >= 0 && intervalIdx < IntervalOptions.Count)
        {
            settings.UpdateIntervalMinutes = IntervalOptions[intervalIdx].Minutes;
        }

        settings.Normalize();
        return settings;
    }

    private void UpdateControlLabelsAndAvailability()
    {
        double az = AzimuthSlider.Value;
        AzimuthValueText.Text = $"{az:0}° ({FormatCardinalDirection(az)})";
        AltitudeValueText.Text = $"{AltitudeSlider.Value:0}°";
        FovValueText.Text = $"{FovSlider.Value:0}°";
        LineOpacityValueText.Text = $"{Math.Round(LineOpacitySlider.Value * 100):0}%";
        MilkyWayIntensityValueText.Text = $"{Math.Round(MilkyWayIntensitySlider.Value * 100):0}%";
        StarBrightnessValueText.Text = $"{StarBrightnessSlider.Value:0.00}x";

        bool showLines = ShowConstellationsCheckBox.IsChecked == true;
        bool showNames = ShowConstellationNamesCheckBox.IsChecked == true;
        bool showMilkyWay = ShowMilkyWayCheckBox.IsChecked == true;
        FamousOnlyCheckBox.IsEnabled = showLines || showNames;
        LineOpacitySlider.IsEnabled = showLines;
        MilkyWayIntensitySlider.IsEnabled = showMilkyWay;
    }

    private static string FormatCardinalDirection(double azimuthDeg)
    {
        string[] dirs = ["北", "北東", "東", "南東", "南", "南西", "西", "北西"];
        int idx = (int)Math.Round(((azimuthDeg % 360.0) + 360.0) % 360.0 / 45.0) % 8;
        return dirs[idx];
    }

    private async Task SchedulePreviewRenderAsync(bool immediate)
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        var cts = new CancellationTokenSource();
        _previewCts = cts;

        try
        {
            if (!immediate)
            {
                // スライダー連続ドラッグ中の不要なレンダリングを間引く
                await Task.Delay(120, cts.Token);
            }

            AppSettings previewSettings = BuildSettingsFromUi();
            (int monW, int monH) = DisplayInfoService.GetPrimaryMonitorResolution();
            string previewLabelPrefix = "プレビュー";

            if (previewSettings.GetResolvedMultiMonitorMode() == MultiMonitorMode.PerMonitor &&
                GetSelectedTargetMonitor() is { } targetMonitor)
            {
                monW = targetMonitor.Width;
                monH = targetMonitor.Height;
                (double az, double alt) = GetDraftForMonitor(targetMonitor);
                previewSettings.ViewAzimuthDeg = az;
                previewSettings.ViewAltitudeDeg = alt;
                previewLabelPrefix = $"モニター{TargetMonitorComboBox.SelectedIndex + 1} プレビュー";
            }

            // モニターと同じアスペクト比でプレビュー用解像度（長辺960px）を決定する
            int previewW = 960;
            int previewH = Math.Clamp((int)Math.Round(960.0 * monH / Math.Max(1, monW)), 360, 960);

            SkyRenderResult result = await _controller.GeneratePreviewAsync(
                previewSettings,
                previewW,
                previewH,
                cts.Token);

            if (cts.Token.IsCancellationRequested)
            {
                return;
            }

            BitmapImage bitmap = LoadBitmapFromBytes(result.PngBytes);
            PreviewImage.Source = bitmap;
            string moonInfo = result.MoonDrawn ? "月あり" : "月なし";
            PreviewMetaText.Text = $"{previewLabelPrefix}: 星 {result.VisibleStarsCount}個 / 惑星 {result.DrawnPlanetsCount}個 / {moonInfo} / 名称 {result.DrawnConstellationNamesCount + result.DrawnPlanetNamesCount}件";
        }
        catch (OperationCanceledException)
        {
            // 新しい変更が来た場合のキャンセルは正常動作
        }
        catch (Exception ex)
        {
            PreviewMetaText.Text = $"プレビュー生成エラー: {ex.Message}";
        }
    }

    private static BitmapImage LoadBitmapFromBytes(byte[] pngBytes)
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

    private void UpdateStatusText(WallpaperStatusSnapshot status)
    {
        if (!string.IsNullOrEmpty(status.LastErrorMessage))
        {
            WallpaperStatusText.Text = $"壁紙更新エラー: {status.LastErrorMessage}";
            return;
        }

        if (status.LastUpdatedLocalTime is { } updatedAt)
        {
            string moonText = status.MoonDrawn ? "月あり" : "月なし";
            string monitorText = status.MonitorCount > 1 ? $" ({status.MonitorCount}画面)" : string.Empty;
            WallpaperStatusText.Text =
                $"最終壁紙更新: {updatedAt:yyyy/MM/dd HH:mm:ss} | {status.Width}x{status.Height}{monitorText} | 星 {status.VisibleStarsCount}個 / 惑星 {status.DrawnPlanetsCount}個 / {moonText}";
        }
        else
        {
            WallpaperStatusText.Text = $"出力解像度: {status.Width}x{status.Height} | 初回の壁紙生成を実行中です...";
        }
    }

    private void Controller_StatusChanged(object? sender, WallpaperStatusSnapshot status)
    {
        Dispatcher.InvokeAsync(() => UpdateStatusText(status));
    }

    private async void SettingsWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await SchedulePreviewRenderAsync(immediate: true);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsWindow_Loaded failed", ex);
            WallpaperStatusText.Text = $"初期化エラー: {ex.Message}";
        }
    }

    private void CityPresetComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializingUi)
        {
            return;
        }

        int idx = CityPresetComboBox.SelectedIndex;
        if (idx > 0 && idx - 1 < CityPresets.All.Count)
        {
            CityPreset preset = CityPresets.All[idx - 1];
            _isInitializingUi = true;
            try
            {
                LatitudeTextBox.Text = preset.LatitudeDeg.ToString("F2", CultureInfo.InvariantCulture);
                LongitudeTextBox.Text = preset.LongitudeDeg.ToString("F2", CultureInfo.InvariantCulture);
            }
            finally
            {
                _isInitializingUi = false;
            }

            _ = SchedulePreviewRenderAsync(immediate: true);
        }
    }

    private void CoordinateTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_isInitializingUi)
        {
            return;
        }

        if (double.TryParse(LatitudeTextBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) &&
            double.TryParse(LongitudeTextBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
        {
            _isInitializingUi = true;
            try
            {
                SelectMatchingCityPreset(lat, lon);
            }
            finally
            {
                _isInitializingUi = false;
            }

            _ = SchedulePreviewRenderAsync(immediate: true);
        }
    }

    private void MultiMonitorModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializingUi || !IsLoaded)
        {
            return;
        }

        _isInitializingUi = true;
        try
        {
            SyncSlidersForCurrentMode();
            UpdateControlLabelsAndAvailability();
        }
        finally
        {
            _isInitializingUi = false;
        }

        _ = SchedulePreviewRenderAsync(immediate: true);
    }

    private void TargetMonitorComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializingUi || !IsLoaded)
        {
            return;
        }

        _isInitializingUi = true;
        try
        {
            SyncSlidersForCurrentMode();
            UpdateControlLabelsAndAvailability();
        }
        finally
        {
            _isInitializingUi = false;
        }

        _ = SchedulePreviewRenderAsync(immediate: true);
    }

    private void BasicModeButton_Click(object sender, RoutedEventArgs e) => ApplySettingsViewMode(isAdvanced: false);
    private void AdvancedModeButton_Click(object sender, RoutedEventArgs e) => ApplySettingsViewMode(isAdvanced: true);

    private void ApplySettingsViewMode(bool isAdvanced)
    {
        _isAdvancedMode = isAdvanced;
        Visibility advancedVisibility = isAdvanced ? Visibility.Visible : Visibility.Collapsed;

        // 詳細パネルの表示/非表示だけを切り替えることで、編集中の値やドラフトを失わずにモードを往復できる
        CoordinatesAdvancedPanel.Visibility = advancedVisibility;
        MultiMonitorAdvancedPanel.Visibility = advancedVisibility;
        AltitudeAndFovAdvancedPanel.Visibility = advancedVisibility;
        ConstellationAdvancedPanel.Visibility = advancedVisibility;
        MilkyWayAdvancedPanel.Visibility = advancedVisibility;
        StarBrightnessAdvancedPanel.Visibility = advancedVisibility;

        var activeStyle = (Style)FindResource("ModeTabActiveButtonStyle");
        var inactiveStyle = (Style)FindResource("ModeTabButtonStyle");
        BasicModeButton.Style = isAdvanced ? inactiveStyle : activeStyle;
        AdvancedModeButton.Style = isAdvanced ? activeStyle : inactiveStyle;
    }

    private void NorthButton_Click(object sender, RoutedEventArgs e) => AzimuthSlider.Value = 0;
    private void EastButton_Click(object sender, RoutedEventArgs e) => AzimuthSlider.Value = 90;
    private void SouthButton_Click(object sender, RoutedEventArgs e) => AzimuthSlider.Value = 180;
    private void WestButton_Click(object sender, RoutedEventArgs e) => AzimuthSlider.Value = 270;

    private void PreviewSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingUi || !IsLoaded)
        {
            return;
        }

        if (ReferenceEquals(sender, AzimuthSlider) || ReferenceEquals(sender, AltitudeSlider))
        {
            if (GetSelectedMultiMonitorMode() == MultiMonitorMode.PerMonitor)
            {
                if (GetSelectedTargetMonitor() is { } target && !string.IsNullOrWhiteSpace(target.MonitorId))
                {
                    _perMonitorDrafts[target.MonitorId] = (AzimuthSlider.Value, AltitudeSlider.Value);
                    UpdateTargetMonitorItemLabel(TargetMonitorComboBox.SelectedIndex);
                }
            }
            else
            {
                _baseViewAzimuthDeg = AzimuthSlider.Value;
                _baseViewAltitudeDeg = AltitudeSlider.Value;
            }
        }

        UpdateControlLabelsAndAvailability();
        _ = SchedulePreviewRenderAsync(immediate: false);
    }

    private void PreviewCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingUi || !IsLoaded)
        {
            return;
        }

        UpdateControlLabelsAndAvailability();
        _ = SchedulePreviewRenderAsync(immediate: true);
    }

    private async void RefreshPreviewButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await SchedulePreviewRenderAsync(immediate: true);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("RefreshPreviewButton_Click failed", ex);
            WallpaperStatusText.Text = $"プレビュー更新エラー: {ex.Message}";
        }
    }

    private async void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        ApplyButton.IsEnabled = false;
        ApplyButton.Content = "反映中...";
        try
        {
            AppSettings newSettings = BuildSettingsFromUi();
            StartupRegistrationService.SetStartupEnabled(RunAtStartupCheckBox.IsChecked == true);
            LoadFromSettings(newSettings);
            await _controller.ApplySettingsAsync(newSettings, updateWallpaperImmediately: true);
            await SchedulePreviewRenderAsync(immediate: true);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("ApplyButton_Click failed", ex);
            WallpaperStatusText.Text = $"設定反映エラー: {ex.Message}";
        }
        finally
        {
            ApplyButton.Content = "保存して壁紙に反映";
            ApplyButton.IsEnabled = true;
        }
    }
}
