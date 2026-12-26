using System.Globalization;
using System.Security;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeyOverlay.Core.Bridge;

/// <summary>Ubicación del archivo JSON que comparten los adaptadores y el overlay.</summary>
public static class ComboBridgeFile
{
    public const string FileName = "combo-bridge.json";

    /// <summary>Ruta por defecto: <c>%APPDATA%\KeyOverlay\combo-bridge.json</c>.</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "KeyOverlay",
        FileName);

    /// <summary>
    /// Ruta efectiva: la configurada (con variables de entorno expandidas) si
    /// es utilizable; si está vacía o es inválida, la de por defecto.
    /// </summary>
    public static string ResolvePath(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured) || configured.Contains('\0')) return DefaultPath;

        try
        {
            string expanded = Environment.ExpandEnvironmentVariables(configured.Trim());
            if (string.IsNullOrWhiteSpace(expanded) || expanded.Contains('\0')) return DefaultPath;
            return Path.GetFullPath(expanded);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            return DefaultPath;
        }
    }
}

/// <summary>
/// Estilo, intensidad y color de una parte del HUD de combo. Cada parte
/// (número, estadísticas, aviso MISS) se personaliza por separado.
/// </summary>
public sealed class ComboPartSettings
{
    public const double MinIntensity = 0.0;
    public const double MaxIntensity = 1.0;
    public const double DefaultIntensity = 0.6;

    /// <summary>Animación de esta parte al acertar.</summary>
    public ComboAnimationStyle Style { get; set; } = ComboAnimationStyle.Pulse;

    /// <summary>Amplitud de la animación (0 = sutil, 1 = marcada).</summary>
    public double Intensity { get; set; } = DefaultIntensity;

    /// <summary>
    /// Color propio en <c>#AARRGGBB</c>. Vacío o null significa «heredar el color
    /// del número», que es lo que ven los perfiles antiguos.
    /// </summary>
    public string? Color { get; set; }

    /// <summary>Copia independiente (los ajustes no comparten referencias).</summary>
    public ComboPartSettings Clone() => new()
    {
        Style = Style,
        Intensity = Intensity,
        Color = Color
    };
}

/// <summary>Animación que hace el número de combo al acertar una nota.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ComboAnimationStyle
{
    /// <summary>Sin animación: el número solo cambia de valor.</summary>
    None,

    /// <summary>Late y se aclara al acertar (comportamiento original).</summary>
    Pulse,

    /// <summary>Rebote elástico: crece de golpe y vuelve con un pequeño rebote.</summary>
    Pop,

    /// <summary>Salta hacia arriba y cae con gravedad simulada.</summary>
    Bounce,

    /// <summary>Entra deslizándose desde la izquierda cada vez que cambia.</summary>
    Slide,

    /// <summary>Gira sobre su eje vertical al cambiar de valor.</summary>
    Flip,

    /// <summary>Parpadea con tono cálido, como si estuviera encendido.</summary>
    Burn
}

/// <summary>
/// Ajustes del HUD de combo que alimenta el puente local. Se guardan dentro de
/// <see cref="Models.AnimationSettings.ComboHud"/> para que cada perfil tenga su
/// propia colocación y estilo.
/// </summary>
public sealed class ComboHudSettings
{
    public const double MinSize = 16;
    public const double MaxSize = 160;
    public const double DefaultSize = 56;

    public const double MinOpacity = 0.1;
    public const double MaxOpacity = 1.0;
    public const double DefaultOpacity = 1.0;

    /// <summary>Tope defensivo de las coordenadas guardadas (px).</summary>
    public const double MaxCoordinate = 4000;

    public const string DefaultColor = "#FFFFFFFF";

    /// <summary>Activa el receptor del puente y muestra el widget de combo.</summary>
    public bool Enabled { get; set; }

    /// <summary>Posición horizontal del widget dentro de la ventana del overlay (px).</summary>
    public double X { get; set; }

    /// <summary>Posición vertical del widget dentro de la ventana del overlay (px).</summary>
    public double Y { get; set; }

    /// <summary>Tamaño base del número de combo en píxeles.</summary>
    public double Size { get; set; } = DefaultSize;

    /// <summary>Color principal del widget en formato #AARRGGBB.</summary>
    public string Color { get; set; } = DefaultColor;

    /// <summary>Opacidad global del widget (0..1).</summary>
    public double Opacity { get; set; } = DefaultOpacity;

    /// <summary>Fuente del HUD (número y estadísticas). Vacío = la de por defecto.</summary>
    public string FontFamily { get; set; } = "";

    /// <summary>HUD en negrita.</summary>
    public bool FontBold { get; set; } = true;

    /// <summary>HUD en cursiva.</summary>
    public bool FontItalic { get; set; }

    /// <summary>Número de combo: estilo, intensidad y color (hereda si está vacío).</summary>
    public ComboPartSettings Number { get; set; } = new();

    /// <summary>Fila de estadísticas (MÁX/FALLOS/PREC.): estilo, intensidad y color.</summary>
    public ComboPartSettings Stats { get; set; } = new();

    /// <summary>Aviso «MISS»: estilo, intensidad y color (rojo por defecto).</summary>
    public ComboPartSettings Miss { get; set; } = new() { Color = "#FFFF4D5E" };

    /// <summary>Aviso de hito (toast) que aparece bajo el HUD al llegar a 50, 100…</summary>
    public ComboToastSettings Toast { get; set; } = new();
}

/// <summary>
/// Instantánea normalizada que escriben los scripts adaptadores de cada motor.
/// Todos los contadores son acumulados de la sesión/canción actual; el overlay
/// los compara con la lectura anterior para saber si hubo acierto o fallo.
/// </summary>
public sealed class ComboSnapshot
{
    /// <summary>Motor que escribe: "psych", "codename", "vslice"...</summary>
    public string Engine { get; init; } = "";

    /// <summary>Identificador de la sesión/canción: cambiarlo reinicia el seguimiento.</summary>
    public string Session { get; init; } = "";

    /// <summary>Nombre de la canción (informativo y también detecta reinicios).</summary>
    public string Song { get; init; } = "";

    /// <summary>Número de secuencia creciente que asigna el adaptador.</summary>
    public long Seq { get; init; }

    /// <summary>Combo actual.</summary>
    public int Combo { get; init; }

    /// <summary>Combo máximo de la sesión.</summary>
    public int MaxCombo { get; init; }

    /// <summary>Fallos acumulados (notas perdidas, incluye holds rotos si el motor los cuenta).</summary>
    public int Misses { get; init; }

    public long Score { get; init; }

    /// <summary>
    /// Precisión normalizada 0..1. Null si el adaptador no la envía: en ese caso
    /// el tracker usa una estimación hits / (hits + misses).
    /// </summary>
    public double? Accuracy { get; init; }

    /// <summary>Aciertos acumulados (solo notas nuevas, nunca ticks de sostenidas).</summary>
    public int Hits { get; init; }

    /// <summary>Pulsaciones fantasma (tecla sin nota), si el motor las distingue.</summary>
    public int GhostTaps { get; init; }

    /// <summary>Notas largas soltadas antes de tiempo.</summary>
    public int SustainDrops { get; init; }

    /// <summary>Marca temporal o número que escribe el adaptador (solo informativo).</summary>
    public string UpdatedAt { get; init; } = "";

    /// <summary>
    /// Parsea el JSON del puente de forma tolerante: campos ausentes o nulos
    /// toman su valor por defecto, los números pueden venir como texto (incluso
    /// con «%» o coma decimal en la precisión) y las propiedades desconocidas se
    /// ignoran. Devuelve false si el texto no es un objeto JSON válido.
    /// </summary>
    public static bool TryParse(string? json, out ComboSnapshot snapshot)
    {
        snapshot = new ComboSnapshot();
        if (string.IsNullOrWhiteSpace(json)) return false;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;

            var props = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in root.EnumerateObject())
                props[prop.Name] = prop.Value;

            snapshot = new ComboSnapshot
            {
                Engine = ReadText(props, "engine"),
                Session = ReadText(props, "session"),
                Song = ReadText(props, "song"),
                Seq = ReadLong(props, "seq"),
                Combo = ReadInt(props, "combo"),
                MaxCombo = ReadInt(props, "maxCombo"),
                Misses = ReadInt(props, "misses"),
                Score = ReadScore(props, "score"),
                Accuracy = ReadAccuracy(props, "accuracy"),
                Hits = ReadInt(props, "hits"),
                GhostTaps = ReadInt(props, "ghostTaps"),
                SustainDrops = ReadInt(props, "sustainDrops"),
                UpdatedAt = ReadText(props, "updatedAt")
            };
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            snapshot = new ComboSnapshot();
            return false;
        }
    }

    /// <summary>Atajo que devuelve null cuando el JSON no es válido.</summary>
    public static ComboSnapshot? Parse(string? json) =>
        TryParse(json, out var snapshot) ? snapshot : null;

    /// <summary>True si dos instantáneas tienen exactamente el mismo contenido.</summary>
    public bool SameContent(ComboSnapshot other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return string.Equals(Engine, other.Engine, StringComparison.Ordinal)
            && string.Equals(Session, other.Session, StringComparison.Ordinal)
            && string.Equals(Song, other.Song, StringComparison.Ordinal)
            && Seq == other.Seq
            && Combo == other.Combo
            && MaxCombo == other.MaxCombo
            && Misses == other.Misses
            && Score == other.Score
            && Nullable.Equals(Accuracy, other.Accuracy)
            && Hits == other.Hits
            && GhostTaps == other.GhostTaps
            && SustainDrops == other.SustainDrops
            && string.Equals(UpdatedAt, other.UpdatedAt, StringComparison.Ordinal);
    }

    // ---- Lectura tolerante de campos ----

    private static bool TryGet(Dictionary<string, JsonElement> props, string name, out JsonElement value)
    {
        if (props.TryGetValue(name, out value)) return true;
        value = default;
        return false;
    }

    private static string ReadText(Dictionary<string, JsonElement> props, string name)
    {
        if (!TryGet(props, name, out var value)) return "";

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => ""
        };
    }

    private static double? ReadDouble(Dictionary<string, JsonElement> props, string name)
    {
        if (!TryGet(props, name, out var value)) return null;

        double result;
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (!value.TryGetDouble(out result)) return null;
        }
        else if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString()?.Trim();
            if (string.IsNullOrEmpty(text)) return null;
            if (text.EndsWith('%')) text = text[..^1].Trim();
            if (text.Length == 0) return null;

            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out result))
            {
                // Tolerancia con la coma decimal («98,5»).
                if (!text.Contains('.') && text.Contains(',') &&
                    double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out result))
                {
                    // result ya tiene el valor.
                }
                else
                {
                    return null;
                }
            }
        }
        else
        {
            return null;
        }

        return double.IsFinite(result) ? result : null;
    }

    private static int ReadInt(Dictionary<string, JsonElement> props, string name)
    {
        double? value = ReadDouble(props, name);
        if (value is not double d || double.IsNaN(d) || d <= 0) return 0;
        if (d >= int.MaxValue) return int.MaxValue;
        return (int)Math.Round(d, MidpointRounding.AwayFromZero);
    }

    private static long ReadLong(Dictionary<string, JsonElement> props, string name)
    {
        double? value = ReadDouble(props, name);
        if (value is not double d || double.IsNaN(d) || d <= 0) return 0;
        if (d >= long.MaxValue) return long.MaxValue;
        return (long)Math.Round(d, MidpointRounding.AwayFromZero);
    }

    private static long ReadScore(Dictionary<string, JsonElement> props, string name)
    {
        if (TryGet(props, name, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt64(out long exact))
        {
            return Math.Max(0, exact);
        }

        return ReadLong(props, name);
    }

    private static double? ReadAccuracy(Dictionary<string, JsonElement> props, string name)
    {
        if (!TryGet(props, name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (ReadDouble(props, name) is not double raw) return null;

        // Acepta fracción (0..1) o porcentaje (0..100) y lo normaliza a 0..1.
        if (raw > 1) raw /= 100.0;
        return Math.Clamp(raw, 0.0, 1.0);
    }
}

/// <summary>Reacción que debe animar el HUD tras aplicar una instantánea.</summary>
public enum ComboReaction
{
    /// <summary>Sin cambio visible (latido, misma instantánea o actualización neutra).</summary>
    None,

    /// <summary>Subió el combo o hubo aciertos: el número late.</summary>
    Hit,

    /// <summary>Hubo fallo, pulsación fantasma, hold roto o cayó el combo: sacudida + MISS.</summary>
    Miss,

    /// <summary>Nueva sesión/canción o reinicio de contadores: se limpia el HUD.</summary>
    Reset
}

/// <summary>Resultado de aplicar una instantánea al <see cref="ComboBridgeTracker"/>.</summary>
public readonly record struct ComboBridgeUpdate
{
    /// <summary>True si el estado del tracker cambió (false = instantánea idéntica).</summary>
    public bool Changed { get; init; }

    /// <summary>True si se adoptó una sesión/canción nueva o se reiniciaron los contadores.</summary>
    public bool SessionChanged { get; init; }

    /// <summary>Animación que corresponde disparar.</summary>
    public ComboReaction Reaction { get; init; }

    public int HitDelta { get; init; }
    public int MissDelta { get; init; }
    public int GhostDelta { get; init; }
    public int SustainDelta { get; init; }

    /// <summary>True si algún contador de fallo creció en esta actualización.</summary>
    public bool HasMiss => MissDelta > 0 || GhostDelta > 0 || SustainDelta > 0;
}

/// <summary>
/// Estado del puente de combo sin UI. Recibe instantáneas ya parseadas, adopta
/// combo/máximo/fallos/precisión como fuente autoritativa y calcula qué
/// animación disparar comparando los contadores con la lectura anterior.
///
/// Reglas:
/// - Una instantánea idéntica solo refresca la marca de actividad (latido).
/// - La primera instantánea, un cambio de <see cref="ComboSnapshot.Session"/> o
///   de <see cref="ComboSnapshot.Song"/>, o contadores que retroceden (reinicio
///   de canción sin cambiar de sesión) reinician el seguimiento sin animación.
/// - Mientras la sesión siga igual, un aumento de fallos, de pulsaciones fantasma,
///   de holds rotos o una caída del combo producen <see cref="ComboReaction.Miss"/>;
///   si no, un aumento de aciertos o del combo produce <see cref="ComboReaction.Hit"/>.
/// </summary>
public sealed class ComboBridgeTracker
{
    /// <summary>Segundos sin escrituras tras los que el puente se considera inactivo.</summary>
    public const double StaleAfterSeconds = 3.0;

    public bool HasData { get; private set; }
    public ComboSnapshot? Snapshot { get; private set; }

    public string Engine { get; private set; } = "";
    public string Session { get; private set; } = "";
    public string Song { get; private set; } = "";
    public long Seq { get; private set; }

    public int Combo { get; private set; }
    public int MaxCombo { get; private set; }
    public int Misses { get; private set; }
    public int Hits { get; private set; }
    public int GhostTaps { get; private set; }
    public int SustainDrops { get; private set; }
    public long Score { get; private set; }

    /// <summary>Precisión normalizada 0..1 (la del snapshot o la estimada).</summary>
    public double Accuracy { get; private set; }

    public string UpdatedAt { get; private set; } = "";

    /// <summary>Último instante (en la misma escala que <c>now</c>, segundos) con actividad.</summary>
    public double LastAcceptedAt { get; private set; }

    /// <summary>True si hay datos y no han pasado más de <see cref="StaleAfterSeconds"/>.</summary>
    public bool IsActive(double now) =>
        HasData && now - LastAcceptedAt <= StaleAfterSeconds;

    /// <summary>Olvida todo el estado del puente.</summary>
    public void Reset()
    {
        HasData = false;
        Snapshot = null;
        Engine = "";
        Session = "";
        Song = "";
        Seq = 0;
        Combo = 0;
        MaxCombo = 0;
        Misses = 0;
        Hits = 0;
        GhostTaps = 0;
        SustainDrops = 0;
        Score = 0;
        Accuracy = 0;
        UpdatedAt = "";
        LastAcceptedAt = 0;
    }

    /// <summary>
    /// Aplica una instantánea. <paramref name="now"/> es el reloj monótono en
    /// segundos con el que se mide la actividad del puente.
    /// </summary>
    public ComboBridgeUpdate Apply(ComboSnapshot snapshot, double now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (HasData && Snapshot is not null && Snapshot.SameContent(snapshot))
        {
            LastAcceptedAt = now;
            return new ComboBridgeUpdate();
        }

        bool sessionKeyChanged = HasData && (
            !string.Equals(Session, snapshot.Session, StringComparison.Ordinal) ||
            !string.Equals(Song, snapshot.Song, StringComparison.Ordinal));

        bool countersWentBack = HasData && !sessionKeyChanged && (
            snapshot.Hits < Hits ||
            snapshot.Misses < Misses ||
            snapshot.GhostTaps < GhostTaps ||
            snapshot.SustainDrops < SustainDrops);

        if (!HasData || sessionKeyChanged || countersWentBack)
        {
            Adopt(snapshot, now, keepMax: false);
            return new ComboBridgeUpdate
            {
                Changed = true,
                SessionChanged = true,
                Reaction = ComboReaction.Reset
            };
        }

        int previousCombo = Combo;
        int hitDelta = Math.Max(0, snapshot.Hits - Hits);
        int missDelta = Math.Max(0, snapshot.Misses - Misses);
        int ghostDelta = Math.Max(0, snapshot.GhostTaps - GhostTaps);
        int sustainDelta = Math.Max(0, snapshot.SustainDrops - SustainDrops);
        bool comboDropped = previousCombo > 0 && snapshot.Combo < previousCombo;

        Adopt(snapshot, now, keepMax: true);

        ComboReaction reaction;
        if (missDelta > 0 || ghostDelta > 0 || sustainDelta > 0 || comboDropped)
            reaction = ComboReaction.Miss;
        else if (hitDelta > 0 || snapshot.Combo > previousCombo)
            reaction = ComboReaction.Hit;
        else
            reaction = ComboReaction.None;

        return new ComboBridgeUpdate
        {
            Changed = true,
            SessionChanged = false,
            Reaction = reaction,
            HitDelta = hitDelta,
            MissDelta = missDelta,
            GhostDelta = ghostDelta,
            SustainDelta = sustainDelta
        };
    }

    private void Adopt(ComboSnapshot snapshot, double now, bool keepMax)
    {
        int previousMax = keepMax ? MaxCombo : 0;

        Engine = snapshot.Engine;
        Session = snapshot.Session;
        Song = snapshot.Song;
        Seq = snapshot.Seq;
        Combo = snapshot.Combo;
        MaxCombo = Math.Max(previousMax, Math.Max(snapshot.MaxCombo, snapshot.Combo));
        Misses = snapshot.Misses;
        Hits = snapshot.Hits;
        GhostTaps = snapshot.GhostTaps;
        SustainDrops = snapshot.SustainDrops;
        Score = snapshot.Score;
        Accuracy = snapshot.Accuracy ?? EstimateAccuracy(snapshot.Hits, snapshot.Misses);
        UpdatedAt = snapshot.UpdatedAt;
        Snapshot = snapshot;
        LastAcceptedAt = now;
        HasData = true;
    }

    /// <summary>Estimación de respaldo cuando el adaptador no envía precisión.</summary>
    public static double EstimateAccuracy(int hits, int misses)
    {
        long total = (long)Math.Max(0, hits) + Math.Max(0, misses);
        return total <= 0 ? 0.0 : Math.Clamp(Math.Max(0, hits) / (double)total, 0.0, 1.0);
    }
}
