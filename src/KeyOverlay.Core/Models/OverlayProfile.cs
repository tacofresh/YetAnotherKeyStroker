using System.Text.Json.Serialization;
using KeyOverlay.Core.Input;

namespace KeyOverlay.Core.Models;

/// <summary>Motor de animación seleccionable por perfil.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AnimationMode
{
    /// <summary>Columnas que crecen al mantener y se desplazan al soltar (estilo osu!).</summary>
    ScrollingLane,

    /// <summary>Flash + borde iluminado con decaimiento exponencial.</summary>
    PulseGlow,

    /// <summary>Rebote elástico de escala + onda expansiva.</summary>
    ScalePopRipple,

    /// <summary>Borde neón que se enciende desde el borde con un anillo que se expande.</summary>
    NeonEdge,

    /// <summary>Impacto: la tecla se comprime y vibra con una sacudida amortiguada.</summary>
    ImpactShake,

    /// <summary>Relleno ascendente: el color sube desde la base mientras se mantiene.</summary>
    RippleFill,

    /// <summary>Doble destello blanco seco, estilo flash fotográfico.</summary>
    BeatFlash,

    /// <summary>Barrido de luz que cruza la tecla al pulsarla.</summary>
    LightSweep,

    /// <summary>Latido doble continuo mientras la tecla está mantenida.</summary>
    HeartbeatPulse
}

/// <summary>
/// Parámetros visuales. Todos los tiempos están en segundos y las velocidades
/// en píxeles/segundo, de modo que la animación es independiente del FPS.
/// </summary>
public sealed class AnimationSettings
{
    public AnimationMode Mode { get; set; } = AnimationMode.ScrollingLane;

    /// <summary>Límite de FPS del overlay: 60, 120, 144 o 240.</summary>
    public int TargetFps { get; set; } = 120;

    // ---- Pulse & Glow ----
    /// <summary>Constante de decaimiento del flash (segundos). Menor = más agresivo.</summary>
    public double PulseDecaySeconds { get; set; } = 0.22;

    /// <summary>Intensidad del halo (0..2).</summary>
    public double GlowStrength { get; set; } = 1.0;

    // ---- Scale pop + ripple ----
    public double ScalePopAmount { get; set; } = 0.16;
    public double ScalePopDecay { get; set; } = 9.0;
    public double ScalePopFrequency { get; set; } = 18.0;
    public double RippleDuration { get; set; } = 0.42;
    public double RippleMaxScale { get; set; } = 1.85;

    // ---- Scrolling lane ----
    /// <summary>Velocidad con la que crece la barra al mantener (px/s).</summary>
    public double LaneGrowthSpeed { get; set; } = 260;

    /// <summary>Altura máxima de la barra dentro de la tecla (px).</summary>
    public double LaneMaxHeight { get; set; } = 96;

    /// <summary>Altura del "shaft" por encima de la tecla donde la barra se desliza al soltar.</summary>
    public double LaneShaftHeight { get; set; } = 110;

    /// <summary>Velocidad de deslizamiento hacia arriba al soltar (px/s).</summary>
    public double LaneScrollSpeed { get; set; } = 620;

    /// <summary>Duración del desvanecido de la barra liberada (s).</summary>
    public double LaneFadeSeconds { get; set; } = 0.24;

    // ---- Neon edge ----
    /// <summary>Escala máxima del anillo neón al expandirse.</summary>
    public double NeonRingMaxScale { get; set; } = 0.55;

    /// <summary>Duración del anillo neón (s).</summary>
    public double NeonRingDuration { get; set; } = 0.5;

    /// <summary>Grosor inicial del anillo neón (px).</summary>
    public double NeonRingThickness { get; set; } = 3.0;

    // ---- Impact shake ----
    /// <summary>Amplitud de la sacudida (px).</summary>
    public double ShakeAmount { get; set; } = 4.5;

    /// <summary>Constante de amortiguación de la sacudida.</summary>
    public double ShakeDecay { get; set; } = 12.0;

    /// <summary>Frecuencia angular de la sacudida (rad/s).</summary>
    public double ShakeFrequency { get; set; } = 48.0;

    /// <summary>Duración máxima de la sacudida (s).</summary>
    public double ShakeDuration { get; set; } = 0.5;

    // ---- Ripple fill ----
    /// <summary>Tiempo que tarda el relleno en cubrir la tecla (s).</summary>
    public double FillRiseSeconds { get; set; } = 0.18;

    /// <summary>Tiempo que tarda el relleno en retirarse al soltar (s).</summary>
    public double FillFadeSeconds { get; set; } = 0.3;

    // ---- Beat flash ----
    /// <summary>Constante de caída del destello (s).</summary>
    public double FlashDuration { get; set; } = 0.09;

    /// <summary>Intensidad del blanco en el destello (0..1).</summary>
    public double FlashStrength { get; set; } = 0.85;

    // ---- Light sweep ----
    /// <summary>Duración del barrido de luz (s).</summary>
    public double SweepDuration { get; set; } = 0.38;

    /// <summary>Ancho de la banda de luz respecto al ancho de la tecla (0..1).</summary>
    public double SweepWidth { get; set; } = 0.45;

    // ---- Heartbeat ----
    /// <summary>Duración de un ciclo completo de latido (s).</summary>
    public double HeartbeatPeriod { get; set; } = 0.85;

    /// <summary>Intensidad del latido (0..2).</summary>
    public double HeartbeatStrength { get; set; } = 1.0;

    // ---- Presentación ----
    public bool ShowLabels { get; set; } = true;
    public bool ShowCounters { get; set; } = true;
    public bool ShowKps { get; set; } = true;

    /// <summary>Muestra la columna TOTAL del HUD.</summary>
    public bool ShowTotal { get; set; } = true;

    /// <summary>Muestra la columna PEAK del HUD.</summary>
    public bool ShowPeak { get; set; } = true;

    public double BackgroundOpacity { get; set; } = 0.34;
    public string BackgroundColor { get; set; } = "#FF0E1118";

    // ---- Forma y tipografía ----
    /// <summary>Radio de esquina global aplicado a todas las teclas.</summary>
    public double KeyCornerRadius { get; set; } = 12;

    public double LabelFontSize { get; set; } = 22;
    public string LabelColor { get; set; } = "#FFFFFFFF";

    public double FooterFontSize { get; set; } = 11;
    public string FooterColor { get; set; } = "#DCFFFFFF";

    /// <summary>Fondo del HUD de métricas (formato #AARRGGBB).</summary>
    public string HudBackgroundColor { get; set; } = "#CC0E1118";

    /// <summary>Opacidad global del HUD (0..1) además de la del color.</summary>
    public double HudOpacity { get; set; } = 1.0;

    /// <summary>Fondo chroma key sólido (alternativa a transparencia real para OBS).</summary>
    public bool ChromaKeyEnabled { get; set; }
    public string ChromaKeyColor { get; set; } = "#FF00FF00";

    public int ClampedFps => TargetFps switch
    {
        <= 60 => 60,
        <= 120 => 120,
        <= 144 => 144,
        _ => 240
    };
}

/// <summary>Una tecla (o botón de mouse) dibujada por el overlay.</summary>
public sealed class KeyBinding
{
    /// <summary>Virtual-Key de Windows. Los botones de mouse usan 0x01..0x06 (ver <see cref="VirtualKeys"/>).</summary>
    public int VirtualKey { get; set; }

    public string Label { get; set; } = "";

    /// <summary>Color de la tecla en formato #AARRGGBB.</summary>
    public string Color { get; set; } = "#FF53D8FF";

    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 64;
    public double Height { get; set; } = 64;
    public double CornerRadius { get; set; } = 12;

    [JsonIgnore]
    public string DisplayLabel => string.IsNullOrWhiteSpace(Label)
        ? VirtualKeys.GetDisplayName(VirtualKey)
        : Label;
}

/// <summary>Layout completo + animación. Se serializa tal cual a JSON.</summary>
public sealed class OverlayProfile
{
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "DFJK";

    /// <summary>Atajo global para resetear contadores. Formato: "Ctrl+Alt+R".</summary>
    public string ResetHotkey { get; set; } = "Ctrl+Alt+R";

    /// <summary>Si true, las pulsaciones con Ctrl+Alt (los propios atajos) no se cuentan.</summary>
    public bool IgnoreHotkeyModifierKeys { get; set; } = true;

    public bool CaptureMouseButtons { get; set; } = true;

    /// <summary>
    /// Escala global del layout. Multiplica posición y tamaño de cada tecla en el
    /// momento de aplicar el perfil, sin tocar los valores guardados, de modo que
    /// subir y bajar la escala nunca degrada las posiciones originales.
    /// </summary>
    public double KeyScale { get; set; } = 1.0;

    /// <summary>Margen interior del canvas en píxeles (aire alrededor de las teclas).</summary>
    public double Padding { get; set; } = 0;

    /// <summary>
    /// Ancho forzado del canvas. Null = se ajusta al contenido. Permite dejar aire
    /// extra (o recortar) sin tocar la posición de las teclas.
    /// </summary>
    public double? CanvasWidth { get; set; }

    /// <summary>Alto forzado del canvas. Null = se ajusta al contenido.</summary>
    public double? CanvasHeight { get; set; }

    public List<KeyBinding> Keys { get; set; } = new();

    public AnimationSettings Animation { get; set; } = new();

    public KeyBinding? Find(int virtualKey) => Keys.FirstOrDefault(k => k.VirtualKey == virtualKey);

    /// <summary>Escala saneada: evita 0 o valores que colapsen el layout.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double ClampedScale => Math.Clamp(KeyScale <= 0 ? 1 : KeyScale, 0.25, 4.0);

    public double ContentWidth =>
        CanvasWidth is double w && w > 0
            ? Math.Max(16, w)
            : Keys.Count == 0
                ? 64
                : Math.Ceiling((Keys.Max(k => k.X + k.Width) + Padding) * ClampedScale);

    public double ContentHeight =>
        CanvasHeight is double h && h > 0
            ? Math.Max(16, h)
            : Keys.Count == 0
                ? 64
                : Math.Ceiling((Keys.Max(k => k.Y + k.Height) + Padding) * ClampedScale);

    public OverlayProfile Clone()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(this, Json.Options);
        return System.Text.Json.JsonSerializer.Deserialize<OverlayProfile>(json, Json.Options)!;
    }
}

/// <summary>Preferencias de la aplicación (no del layout).</summary>
public sealed class AppSettings
{
    public string? ActiveProfile { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    /// <summary>
    /// Click-through: llega desactivado a propósito. La primera vez que se abre
    /// el programa el usuario necesita poder hacer clic en el overlay para
    /// descubrir el menú; si la ventana ignorase el ratón no habría forma de
    /// llegar a la configuración sin conocer los atajos.
    /// </summary>
    public bool ClickThrough { get; set; }
    public bool MetricsVisible { get; set; } = true;

    /// <summary>Idioma de la interfaz: "Spanish" (por defecto) o "English".</summary>
    public string? Language { get; set; }

    /// <summary>
    /// Última versión cuya actualización descartó el usuario («Volver»). No se
    /// vuelve a avisar de ella, pero sí de cualquier versión posterior.
    /// </summary>
    public string? DismissedVersion { get; set; }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}

/// <summary>Opciones JSON compartidas (indentado + enums como texto).</summary>
public static class Json
{
    public static readonly System.Text.Json.JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };
}
