using System.Text.Json;
using System.Text.Json.Serialization;

namespace BirdsHunterInstaller;

/// <summary>Install record kept in %LOCALAPPDATA%\BirdsHunterOffline\state.json.</summary>
public sealed class AppState
{
    public string? GamePath { get; set; }
    public string? InstalledTag { get; set; }
    public string? InstalledAt { get; set; }
    public string? BackupDir { get; set; }
    public List<string> Files { get; set; } = new();
    public List<string> BackedUpFiles { get; set; } = new();
    public List<string> CreatedDirs { get; set; } = new();

    private static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BirdsHunterOffline");

    public static string StatePath => Path.Combine(Dir, "state.json");

    public static AppState Load()
    {
        try
        {
            if (File.Exists(StatePath))
            {
                var state = JsonSerializer.Deserialize(File.ReadAllText(StatePath), StateJsonContext.Default.AppState);
                if (state != null) return state;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Ui.Warn($"Could not read install state: {ex.Message}");
        }
        return new AppState();
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(StatePath, JsonSerializer.Serialize(this, StateJsonContext.Default.AppState));
    }

    public static void Delete() => File.Delete(StatePath);
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppState))]
internal partial class StateJsonContext : JsonSerializerContext
{
}
