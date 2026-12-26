using System.Text.Json;
using KeyOverlay.Core.Animation;
using KeyOverlay.Core.Bridge;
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
            if (profile is null) return null;

            // Los perfiles anteriores al HUD por partes no traen las claves: se
            // migran heredando el color único que tenía el widget.
            bool hasComboParts = json.Contains("\"Number\"", StringComparison.Ordinal)
                || json.Contains("\"Stats\"", StringComparison.Ordinal)
                || json.Contains("\"Miss\"", StringComparison.Ordinal);

            return Normalize(profile, name, hasComboParts);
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
            var settings = JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings();
            if (settings.ComboBridgePath is not null)
            {
                settings.ComboBridgePath = settings.ComboBridgePath.Trim();
                if (settings.ComboBridgePath.Length == 0) settings.ComboBridgePath = null;
            }
            if (settings.ComboGamePath is not null)
            {
                settings.ComboGamePath = settings.ComboGamePath.Trim();
                if (settings.ComboGamePath.Length == 0) settings.ComboGamePath = null;
            }
            if (string.IsNullOrWhiteSpace(settings.ComboGameEngine)) settings.ComboGameEngine = null;
            return settings;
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

    private static OverlayProfile Normalize(OverlayProfile profile, string fallbackName, bool hasComboParts = true)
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

            // Marco: color vacío o ilegible = automático; grosor saneado al rango del panel.
            if (!Rgba.TryParse(key.BorderColor, out _)) key.BorderColor = "";
            if (!double.IsFinite(key.BorderThickness)) key.BorderThickness = 1.5;
            key.BorderThickness = Math.Clamp(key.BorderThickness, 0, 12);
            if (!Enum.IsDefined(key.BorderAnimation)) key.BorderAnimation = BorderAnimationMode.Auto;
        }

        // Notas al pulsar: enums válidos y valores numéricos dentro del rango del panel.
        var anim = profile.Animation;
        if (!Enum.IsDefined(anim.NoteStyle)) anim.NoteStyle = NoteStyle.Pill;
        if (!Enum.IsDefined(anim.NoteDirection)) anim.NoteDirection = NoteScrollDirection.Up;
        if (!double.IsFinite(anim.NoteSpeed)) anim.NoteSpeed = 180;
        anim.NoteSpeed = Math.Clamp(anim.NoteSpeed, 20, 900);
        if (!double.IsFinite(anim.NoteSize)) anim.NoteSize = 14;
        anim.NoteSize = Math.Clamp(anim.NoteSize, 4, 48);
        if (!double.IsFinite(anim.NoteOpacity)) anim.NoteOpacity = 0.95;
        anim.NoteOpacity = Math.Clamp(anim.NoteOpacity, 0.05, 1);
        if (!double.IsFinite(anim.NoteBandHeight) || anim.NoteBandHeight <= 0)
            anim.NoteBandHeight = 0;
        else
            anim.NoteBandHeight = Math.Clamp(anim.NoteBandHeight, NoteField.MinManualBand, NoteField.MaxManualBand);

        // Tipografía: vacío significa «la fuente de siempre», así un perfil antiguo
        // no cambia de aspecto. Un nombre con caracteres imposibles se descarta.
        anim.LabelFontFamily = SanitizeFontName(anim.LabelFontFamily);
        anim.FooterFontFamily = SanitizeFontName(anim.FooterFontFamily);
        anim.HudFontFamily = SanitizeFontName(anim.HudFontFamily);

        // Aspecto de la barra de métricas: un valor desconocido vuelve a la caja clásica.
        if (!Enum.IsDefined(anim.HudStyle)) anim.HudStyle = HudStyle.Classic;

        // Posición del grupo de métricas: lo desconocido vuelve a la izquierda.
        if (!Enum.IsDefined(anim.HudAlignment)) anim.HudAlignment = HudAlignment.Left;

        // HUD de combo: admite perfiles antiguos (sin sección) y repara valores raros.
        anim.ComboHud ??= new ComboHudSettings();
        var combo = anim.ComboHud;
        if (!Rgba.TryParse(combo.Color, out _)) combo.Color = ComboHudSettings.DefaultColor;
        if (!double.IsFinite(combo.X)) combo.X = 0;
        combo.X = Math.Clamp(combo.X, 0, ComboHudSettings.MaxCoordinate);
        if (!double.IsFinite(combo.Y)) combo.Y = 0;
        combo.Y = Math.Clamp(combo.Y, 0, ComboHudSettings.MaxCoordinate);
        if (!double.IsFinite(combo.Size)) combo.Size = ComboHudSettings.DefaultSize;
        combo.Size = Math.Clamp(combo.Size, ComboHudSettings.MinSize, ComboHudSettings.MaxSize);
        if (!double.IsFinite(combo.Opacity)) combo.Opacity = ComboHudSettings.DefaultOpacity;
        combo.Opacity = Math.Clamp(combo.Opacity, ComboHudSettings.MinOpacity, ComboHudSettings.MaxOpacity);
        if (combo.FontFamily is null || combo.FontFamily.Contains('\0')) combo.FontFamily = "";
        combo.FontFamily = SanitizeFontName(combo.FontFamily);

        // Perfiles anteriores al HUD por partes: el color único pasa al número y las
        // estadísticas, y el MISS mantiene el rojo salvo que el usuario lo cambiara.
        if (!hasComboParts)
        {
            bool defaultColor = string.Equals(combo.Color, ComboHudSettings.DefaultColor,
                StringComparison.OrdinalIgnoreCase);

            combo.Number = new ComboPartSettings { Color = combo.Color };
            combo.Stats = new ComboPartSettings { Color = combo.Color };
            combo.Miss = new ComboPartSettings { Color = defaultColor ? "#FFFF4D5E" : combo.Color };
        }

        NormalizeComboPart(combo.Number, "#FFFF0000", inheritFallback: true);
        NormalizeComboPart(combo.Stats, "#FFFF0000", inheritFallback: true);
        NormalizeComboPart(combo.Miss, "#FFFF4D5E", inheritFallback: false);

        NormalizeComboToast(combo.Toast ??= new ComboToastSettings());

        return profile;
    }

    /// <summary>
    /// Deja el aviso de hito en valores usables: números dentro de rango, rutas
    /// cortas y sin caracteres de control, y un modo de repetición conocido.
    /// </summary>
    private static void NormalizeComboToast(ComboToastSettings toast)
    {
        if (!double.IsFinite(toast.Width)) toast.Width = ComboToastSettings.DefaultWidth;
        toast.Width = Math.Clamp(toast.Width, ComboToastSettings.MinWidth, ComboToastSettings.MaxWidth);

        if (!double.IsFinite(toast.Duration)) toast.Duration = ComboToastSettings.DefaultSeconds;
        toast.Duration = Math.Clamp(toast.Duration, ComboToastSettings.MinSeconds, ComboToastSettings.MaxSeconds);

        if (!double.IsFinite(toast.Opacity)) toast.Opacity = ComboToastSettings.DefaultOpacity;
        toast.Opacity = Math.Clamp(toast.Opacity, ComboToastSettings.MinOpacity, ComboToastSettings.MaxOpacity);

        if (!Enum.IsDefined(toast.Repeat)) toast.Repeat = ComboToastRepeat.PerSong;

        toast.Images ??= new List<string>();

        var cleaned = new List<string>();
        foreach (string? raw in toast.Images)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;

            string trimmed = raw.Trim();
            if (trimmed.Length > 400) continue;
            if (trimmed.Contains('\0')) continue;
            if (cleaned.Contains(trimmed, StringComparer.OrdinalIgnoreCase)) continue;

            cleaned.Add(trimmed);
            if (cleaned.Count >= ComboToastSettings.MaxPaths) break;
        }

        toast.Images = cleaned;
    }

    /// <summary>
    /// Un nombre de fuente válido es texto corto y sin caracteres de control.
    /// Cualquier otra cosa cae en «Predeterminada» (vacío) en vez de romper el dibujado.
    /// </summary>
    private static string SanitizeFontName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";

        string trimmed = name.Trim();
        if (trimmed.Length > 128) return "";
        foreach (char c in trimmed)
            if (char.IsControl(c)) return "";

        return trimmed;
    }

    /// <summary>Sanea estilo, intensidad y color de una parte del HUD de combo.</summary>
    private static void NormalizeComboPart(ComboPartSettings? part, string fallbackColor, bool inheritFallback)
    {
        if (part is null) return;

        if (!Enum.IsDefined(part.Style)) part.Style = ComboAnimationStyle.Pulse;
        if (!double.IsFinite(part.Intensity)) part.Intensity = ComboPartSettings.DefaultIntensity;
        part.Intensity = Math.Clamp(part.Intensity, ComboPartSettings.MinIntensity, ComboPartSettings.MaxIntensity);

        // Color ilegible: se descarta. Vacío se conserva como «heredar» salvo en el
        // MISS, que siempre necesita un color visible.
        if (!string.IsNullOrWhiteSpace(part.Color) && !Rgba.TryParse(part.Color, out _))
            part.Color = inheritFallback ? null : fallbackColor;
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
