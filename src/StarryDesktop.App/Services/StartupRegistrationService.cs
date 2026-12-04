#nullable enable

using System;
using System.IO;
using Microsoft.Win32;

namespace StarryDesktop.App.Services;

/// <summary>
/// Windows のサインイン時に StarryDesktop をタスクトレイ常駐（--minimized）で自動起動する設定を管理します。
/// </summary>
public static class StartupRegistrationService
{
    private const string RunRegistrySubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "StarryDesktop";

    /// <summary>
    /// 現在のユーザーアカウントで Windows 起動時の自動開始が有効になっているかどうかを返します。
    /// </summary>
    public static bool IsStartupEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistrySubKey, writable: false);
            return key?.GetValue(AppValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("Failed to read Windows startup registration", ex);
            return false;
        }
    }

    /// <summary>
    /// Windows 起動時の自動開始を有効または無効にします。
    /// </summary>
    public static void SetStartupEnabled(bool enabled)
    {
        using RegistryKey? key = Registry.CurrentUser.CreateSubKey(RunRegistrySubKey, writable: true);
        if (key is null)
        {
            throw new InvalidOperationException("Failed to open Windows Run registry key.");
        }

        if (enabled)
        {
            string exePath = ResolveExecutablePath();
            key.SetValue(AppValueName, $"\"{exePath}\" --minimized", RegistryValueKind.String);
            AppLogger.LogInfo($"Enabled startup registration: {exePath}");
        }
        else
        {
            key.DeleteValue(AppValueName, throwOnMissingValue: false);
            AppLogger.LogInfo("Disabled startup registration.");
        }
    }

    /// <summary>
    /// 自動起動に登録する実行ファイルパスを解決します。dotnet.exe 経由で起動された場合はアプリ本体の .exe を優先します。
    /// </summary>
    public static string ResolveExecutablePath()
    {
        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath) &&
            !string.Equals(Path.GetFileName(processPath), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFullPath(processPath);
        }

        string candidateExe = Path.Combine(AppContext.BaseDirectory, "StarryDesktop.exe");
        if (File.Exists(candidateExe))
        {
            return Path.GetFullPath(candidateExe);
        }

        return processPath ?? candidateExe;
    }
}
