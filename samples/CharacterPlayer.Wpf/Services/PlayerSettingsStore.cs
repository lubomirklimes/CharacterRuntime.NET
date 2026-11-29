using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CharacterPlayer.Wpf.Models;

namespace CharacterPlayer.Wpf.Services;

/// <summary>Loads and saves <see cref="PlayerSettings"/> as JSON (default: %LOCALAPPDATA%\CharacterPlayer\settings.json). A missing or
/// unreadable file gives the defaults; a failed save is reported, never thrown at the user.</summary>
public sealed class PlayerSettingsStore(string? path = null)
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public string Path { get; } = path ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CharacterPlayer", "settings.json");

    public PlayerSettings Load()
    {
        try { return File.Exists(Path) ? JsonSerializer.Deserialize<PlayerSettings>(File.ReadAllText(Path), Json) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return new(); }
    }
    /// <returns>Null on success, else the problem.</returns>
    public string? Save(PlayerSettings settings)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            string temp = Path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json));
            File.Move(temp, Path, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
    }
}
