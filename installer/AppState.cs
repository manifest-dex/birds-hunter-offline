using System.Text.Json;
using System.Text.Json.Serialization;

namespace BirdsHunterInstaller;

/// <summary>Install record kept in %LOCALAPPDATA%\BirdsHunterOffline\state.json.</summary>
public sealed class AppState
{
    public string? GamePath { get; set; }
    public string? InstalledTag { get; set; }
    /// <summary>The version installed before the current one, so a bad release can be rolled back.</summary>
    public string? PreviousTag { get; set; }
    public string? InstalledAt { get; set; }
    public string? BackupDir { get; set; }
    /// <summary>Release channel the user chose last time (stable unless they asked for beta).</summary>
    public string? Channel { get; set; }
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

    /// <summary>A second copy beside the game, so wiping the Windows profile does not orphan an install.</summary>
    public static string MirrorPath(string gameDir) => Path.Combine(gameDir, "BirdsHunterOffline.install.json");

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        var json = JsonSerializer.Serialize(this, StateJsonContext.Default.AppState);
        File.WriteAllText(StatePath, json);

        try
        {
            if (!string.IsNullOrEmpty(GamePath) && Directory.Exists(GamePath))
                File.WriteAllText(MirrorPath(GamePath), json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Recovers the install record from the game folder when %LOCALAPPDATA% no longer has one.</summary>
    public static AppState? TryLoadMirror(string gameDir)
    {
        try
        {
            var path = MirrorPath(gameDir);
            if (!File.Exists(path)) return null;
            var state = JsonSerializer.Deserialize(File.ReadAllText(path), StateJsonContext.Default.AppState);
            return state is { Files.Count: > 0 } ? state : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Delete() => File.Delete(StatePath);

    public static void DeleteMirror(string gameDir)
    {
        try
        {
            var path = MirrorPath(gameDir);
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppState))]
internal partial class StateJsonContext : JsonSerializerContext
{
}
