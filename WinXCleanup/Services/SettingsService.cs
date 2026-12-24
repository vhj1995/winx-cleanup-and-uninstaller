using System.Text.Json;
using WinXCleanup.Models;

namespace WinXCleanup.Services;

public interface ISettingsService
{
    AppSettings Current { get; }
    AppSettings Load();
    void Save();
}

/// <summary>
/// Persists user preferences strictly under %LOCALAPPDATA%\WinXCleanup\settings.json
/// so zero files are ever created alongside the portable executable.
/// </summary>
public sealed class SettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public static string SettingsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinXCleanup");

    public static string SettingsFilePath => Path.Combine(SettingsDirectory, "settings.json");

    public AppSettings Current { get; private set; } = new();

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                string json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    Current = loaded;
                    return Current;
                }
            }
        }
        catch
        {
            // Fall back to defaults on corrupted/unreadable settings
        }

        Current = new AppSettings();
        return Current;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            string json = JsonSerializer.Serialize(Current, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
        }
        catch
        {
            // Ignore write errors on restricted profiles
        }
    }
}
