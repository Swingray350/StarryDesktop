#nullable enable

using System.Text.Json;

namespace StarryDesktop.Core.Settings;

/// <summary>
/// <see cref="AppSettings"/> をローカルJSONファイルへ永続化・復元するストアです。
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    /// <summary>
    /// 設定ファイルの保存先フルパス。
    /// </summary>
    public string FilePath { get; }

    /// <summary>
    /// 規定の保存先（%LocalAppData%\StarryDesktop\settings.json）を使用するインスタンスを生成します。
    /// </summary>
    public SettingsStore()
        : this(GetDefaultSettingsPath())
    {
    }

    /// <summary>
    /// 任意のファイルパスを指定してインスタンスを生成します（主にテスト用）。
    /// </summary>
    /// <param name="filePath">読み書き対象の設定ファイルパス。</param>
    public SettingsStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Settings file path must not be empty.", nameof(filePath));
        }

        FilePath = filePath;
    }

    /// <summary>
    /// 設定ファイルが既に存在するかどうかを返します。
    /// </summary>
    public bool Exists => File.Exists(FilePath);

    /// <summary>
    /// 設定ファイルを読み込みます。ファイルが存在しない場合やJSONが破損している場合は既定値を返します。
    /// </summary>
    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                var defaults = new AppSettings();
                defaults.Normalize();
                return defaults;
            }

            string json = File.ReadAllText(FilePath);
            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
            AppSettings result = loaded ?? new AppSettings();
            result.Normalize();
            return result;
        }
        catch (Exception)
        {
            // 設定ファイル破損時でもアプリが起動不能にならないよう既定値へフォールバックする
            var fallback = new AppSettings();
            fallback.Normalize();
            return fallback;
        }
    }

    /// <summary>
    /// 設定を正規化した上でJSONファイルへ保存します。
    /// </summary>
    /// <param name="settings">保存対象の設定。</param>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        settings.Normalize();
        string? directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string json = JsonSerializer.Serialize(settings, SerializerOptions);
        File.WriteAllText(FilePath, json);
    }

    private static string GetDefaultSettingsPath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "StarryDesktop", "settings.json");
    }
}
