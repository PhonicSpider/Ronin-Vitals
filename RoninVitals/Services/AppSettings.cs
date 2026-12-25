using System.IO;
using System.Text.Json;

namespace RoninVitals.Services;

public sealed record AppSettings(bool StartAsAdministrator = false);

/// <summary>The settings file of the signed-in person. A damaged or unreadable one reads as the defaults.</summary>
public sealed class AppSettingsStore(string path)
{
    public static AppSettingsStore ForThisPc()
    {
        using var user = UserLocations.Resolve();
        var local = user?.LocalAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new(PortableCopy.Place(Path.Combine(local, "Ronin Vitals", "settings.json"), "settings.json"));
    }

    public AppSettings Load()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    /// <summary>Null when saved, otherwise why not.</summary>
    public string? Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(settings));
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return "Windows refused to write the settings file, so the setting was not saved.";
        }
        catch (IOException exception)
        {
            return $"The setting was not saved: {exception.Message}";
        }
    }
}
