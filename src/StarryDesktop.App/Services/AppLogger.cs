#nullable enable

using System;
using System.IO;

namespace StarryDesktop.App.Services;

/// <summary>
/// アプリケーションの動作状況や予期しない例外をローカルファイルへ安全に記録するロガーです。
/// ログ書き込み自体の失敗でアプリが強制終了しないよう例外を内部で吸収します。
/// </summary>
public static class AppLogger
{
    private static readonly object LogLock = new();
    private static readonly string LogFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "StarryDesktop",
        "app.log");

    /// <summary>
    /// 情報ログを記録します。
    /// </summary>
    public static void LogInfo(string message)
    {
        WriteLine($"[INFO] {message}");
    }

    /// <summary>
    /// エラーと例外詳細を記録します。
    /// </summary>
    public static void LogError(string context, Exception? exception)
    {
        string detail = exception is null
            ? context
            : $"{context}: {exception.GetType().Name}: {exception.Message}{Environment.NewLine}{exception.StackTrace}";
        WriteLine($"[ERROR] {detail}");
    }

    private static void WriteLine(string formattedBody)
    {
        try
        {
            string line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {formattedBody}{Environment.NewLine}";
            lock (LogLock)
            {
                string? directory = Path.GetDirectoryName(LogFilePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.AppendAllText(LogFilePath, line);
            }
        }
        catch (Exception)
        {
            // ログ出力失敗でメイン処理や常駐動作を止めないため無視する
        }
    }
}
