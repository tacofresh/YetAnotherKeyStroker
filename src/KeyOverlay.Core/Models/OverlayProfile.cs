using System.Text.Json.Serialization;
using KeyOverlay.Core.Bridge;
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
/// Animación propia del marco de una tecla sobre el tamaño y color elegidos.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BorderAnimationMode
{
    /// <summary>Sin efecto propio: acompaña a la animación de la tecla.</summary>
    Auto,

    /// <summary>Late y se ilumina al pulsar; sigue latiendo mientras se mantiene.</summary>
    Pulse,

    /// <summary>Brilla y se apaga suavemente en reposo.</summary>
    Breathing,

    /// <summary>Recorre los colores del arcoíris en reposo.</summary>
    Rainbow,

    /// <summary>Destello blanco seco al pulsar.</summary>
    Flash
}

/// <summary>Estilo de las notas que salen al pulsar cada tecla.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NoteStyle
{
    /// <summary>Píldora redondeada con brillo.</summary>
    Pill,

    /// <summary>Cometa con cabeza brillante y cola degradada.</summary>
    Comet,

    /// <summary>Rombo (chispa) que gira suavemente.</summary>
    Diamond,

    /// <summary>Anillo/onda que se expande mientras viaja.</summary>
    Ring,

    /// <summary>Nota musical (♪) que se balancea.</summary>
    MusicNote
}

/// <summary>Aspecto de la barra de métricas (TOTAL/KPS/PEAK).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HudStyle
{
    /// <summary>Caja oscura con borde fino: el aspecto de siempre.</summary>
    Classic,

    /// <summary>Sin caja: solo los números, con una sombra suave para que se lean.</summary>
    Minimal,

    /// <summary>Borde y halo del color de acento (el del KPS).</summary>
    Neon,

    /// <summary>Fondo translúcido claro y borde definido.</summary>
    Pill
}

/// <summary>Posición horizontal del grupo TOTAL/KPS/PEAK dentro de la barra.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HudAlignment
{
    /// <summary>Pegado al borde izquierdo: el aspecto de siempre.</summary>
    Left,

    /// <summary>Centrado en la barra.</summary>
    Center,

    /// <summary>Pegado al borde derecho.</summary>
    Right
}

/// <summary>Hacia dónde viajan las notas al salir de la tecla.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NoteScrollDirection
{
    Up,
    Down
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

    // ---- Notas al pulsar ----
    /// <summary>Lanza una nota flotante desde cada tecla pulsada.</summary>
    public bool ShowNotes { get; set; }

    /// <summary>Estilo de las notas (píldora, cometa, rombo, anillo o nota musical).</summary>
    public NoteStyle NoteStyle { get; set; } = NoteStyle.Pill;

    /// <summary>Dirección en la que viajan las notas desde la tecla.</summary>
    public NoteScrollDirection NoteDirection { get; set; } = NoteScrollDirection.Up;

    /// <summary>Velocidad de las notas en píxeles por segundo.</summary>
    public double NoteSpeed { get; set; } = 180;

    /// <summary>Tamaño base de la nota en píxeles.</summary>
    public double NoteSize { get; set; } = 14;

    /// <summary>Opacidad máxima de las notas (0..1).</summary>
    public double NoteOpacity { get; set; } = 0.95;

    /// <summary>
    /// Altura del área de notas en píxeles (hasta dónde viajan desde la tecla).
    /// 0 = automática: velocidad × 0,8 s, entre 96 y 280 px.
    /// </summary>
    public double NoteBandHeight { get; set; }

    // ---- HUD de combo (puente FNF) ----
    /// <summary>
    /// Ajustes del widget de combo alimentado por el puente local de archivo.
    /// Null en perfiles antiguos: ProfileStore lo repara al cargar.
    /// </summary>
    public ComboHudSettings ComboHud { get; set; } = new();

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

    /// <summary>Fuente de la etiqueta de cada tecla. Vacío = la del sistema.</summary>
    public string LabelFontFamily { get; set; } = "";

    /// <summary>Etiqueta en negrita.</summary>
    public bool LabelFontBold { get; set; }

    /// <summary>Etiqueta en cursiva.</summary>
    public bool LabelFontItalic { get; set; }

    public double FooterFontSize { get; set; } = 11;
    public string FooterColor { get; set; } = "#DCFFFFFF";

    /// <summary>Fuente del pie (contador y KPS). Vacío = la del sistema.</summary>
    public string FooterFontFamily { get; set; } = "";

    /// <summary>Pie en negrita (es como se dibuja por defecto).</summary>
    public bool FooterFontBold { get; set; } = true;

    /// <summary>Pie en cursiva.</summary>
    public bool FooterFontItalic { get; set; }

    /// <summary>Fondo del HUD de métricas (formato #AARRGGBB).</summary>
    public string HudBackgroundColor { get; set; } = "#CC0E1118";
    /// <summary>Opacidad global del HUD (0..1) además de la del color.</summary>
    public double HudOpacity { get; set; } = 1.0;

    /// <summary>Aspecto de la barra de métricas.</summary>
    public HudStyle HudStyle { get; set; } = HudStyle.Classic;

    /// <summary>Posición de TOTAL/KPS/PEAK dentro de la barra.</summary>
    public HudAlignment HudAlignment { get; set; } = HudAlignment.Left;

    /// <summary>Fuente de la barra de métricas (TOTAL/KPS/PEAK). Vacío = la del sistema.</summary>
    public string HudFontFamily { get; set; } = "";

    /// <summary>Números de la barra de métricas en negrita (es su aspecto por defecto).</summary>
    public bool HudFontBold { get; set; } = true;

    /// <summary>Números de la barra de métricas en cursiva.</summary>
    public bool HudFontItalic { get; set; }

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

    /// <summary>
    /// Color del marco en formato #AARRGGBB. Vacío = automático: se deriva del
    /// color de la tecla como hasta ahora y acompaña a las animaciones.
    /// </summary>
    public string BorderColor { get; set; } = "";

    /// <summary>
    /// Grosor base del marco en píxeles (escala 1). Las animaciones suman su
    /// variación sobre este valor; 1.5 es el grosor original en reposo.
    /// </summary>
    public double BorderThickness { get; set; } = 1.5;

    /// <summary>
    /// Animación propia del marco (independiente de la animación de la tecla).
    /// Auto conserva el comportamiento original y hace reaccionar al color propio.
    /// </summary>
    public BorderAnimationMode BorderAnimation { get; set; } = BorderAnimationMode.Auto;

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
    /// Ruta del archivo JSON que escriben los scripts adaptadores del puente
    /// FNF. Null o vacía = <c>%APPDATA%\KeyOverlay\combo-bridge.json</c>.
    /// </summary>
    public string? ComboBridgePath { get; set; }

    /// <summary>
    /// Último juego donde se instaló el adaptador (ruta del ejecutable). Permite
    /// reparar la instalación con el juego cerrado, que es el caso normal.
    /// </summary>
    public string? ComboGamePath { get; set; }

    /// <summary>Motor del último juego instalado ("Psych", "Codename" o "VSlice").</summary>
    public string? ComboGameEngine { get; set; }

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
