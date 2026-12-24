using System.Text.Json;
using KeyOverlay.Core.Models;

namespace KeyOverlay.Core.Storage;

/// <summary>
/// Persistencia en disco. Los perfiles viven en
/// <c>%APPDATA%\KeyOverlay\profiles\*.json</c> y las preferencias en
/// <c>%APPDATA%\KeyOverlay\settings.json</c>. La escritura es atómica
/// (archivo temporal + <see cref="File.Move(string,string,bool)"/>) para no
/// corromper el perfil si la app se cierra a mitad de guardado.
/// </summary>
public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions Options = Models.Json.Options;

    public ProfileStore(string? rootDirectory = null)
    {
        Root = rootDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "KeyOverlay");

        ProfilesDirectory = Path.Combine(Root, "profiles");
        Directory.CreateDirectory(ProfilesDirectory);
    }

    public string Root { get; }
    public string ProfilesDirectory { get; }
    public string SettingsPath => Path.Combine(Root, "settings.json");

    public IReadOnlyList<string> ListProfiles()
    {
        return Directory.EnumerateFiles(ProfilesDirectory, "*.json")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public string PathFor(string name) =>
        Path.Combine(ProfilesDirectory, SanitizeFileName(name) + ".json");

    public OverlayProfile? Load(string name)
    {
        var path = PathFor(name);
        if (!File.Exists(path)) return null;

        try
        {
            var json = File.ReadAllText(path);
            var profile = JsonSerializer.Deserialize<OverlayProfile>(json, Options);
            return profile is null ? null : Normalize(profile, name);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Save(OverlayProfile profile)
    {
        Directory.CreateDirectory(ProfilesDirectory);
        WriteAtomic(PathFor(profile.Name), JsonSerializer.Serialize(profile, Options));
    }

    public bool Delete(string name)
    {
        var path = PathFor(name);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    public AppSettings LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new AppSettings();
            var json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        Directory.CreateDirectory(Root);
        WriteAtomic(SettingsPath, JsonSerializer.Serialize(settings, Options));
    }

    /// <summary>
    /// Si no hay ningún perfil en disco, materializa los presets de fábrica.
    /// Devuelve el nombre del perfil activo.
    /// </summary>
    public string EnsureDefaultProfiles(AppSettings settings, IEnumerable<OverlayProfile> factoryPresets)
    {
        var existing = ListProfiles();

        if (existing.Count == 0)
        {
            foreach (var preset in factoryPresets)
                Save(preset);

            existing = ListProfiles();
        }

        if (string.IsNullOrWhiteSpace(settings.ActiveProfile) || !existing.Contains(settings.ActiveProfile))
        {
            settings.ActiveProfile = existing.FirstOrDefault() ?? "DFJK";
            SaveSettings(settings);
        }

        return settings.ActiveProfile!;
    }

    private static OverlayProfile Normalize(OverlayProfile profile, string fallbackName)
    {
        if (string.IsNullOrWhiteSpace(profile.Name)) profile.Name = fallbackName;

        profile.Animation ??= new AnimationSettings();
        profile.Keys ??= new List<KeyBinding>();

        // Deduplicar VKs (un layout no puede tener la misma tecla dos veces sin ambigüedad de stats).
        var seen = new HashSet<int>();
        profile.Keys = profile.Keys
            .Where(k => k is not null && k.VirtualKey > 0 && seen.Add(k.VirtualKey))
            .ToList();

        foreach (var key in profile.Keys)
        {
            if (string.IsNullOrWhiteSpace(key.Color)) key.Color = "#FF53D8FF";
            if (key.Width <= 0) key.Width = 64;
            if (key.Height <= 0) key.Height = 64;
            if (key.CornerRadius < 0) key.CornerRadius = 0;
        }

        return profile;
    }

    private static void WriteAtomic(string path, string contents)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, contents);
        File.Move(temp, path, overwrite: true);
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Where(c => !invalid.Contains(c)).ToArray()).Trim();
        return string.IsNullOrEmpty(cleaned) ? "profile" : cleaned;
    }
}
