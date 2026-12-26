using System.Reflection;

namespace KeyOverlay.Core.Bridge;

/// <summary>Motor de FNF para el que se genera el adaptador del puente.</summary>
public enum BridgeEngine
{
    /// <summary>No se ha podido identificar el juego.</summary>
    Unknown = 0,

    /// <summary>Psych Engine y sus forks con scripts Lua.</summary>
    Psych = 1,

    /// <summary>Codename Engine (HScript).</summary>
    Codename = 2,

    /// <summary>Friday Night Funkin' V-Slice (Polymod, .hxc).</summary>
    VSlice = 3
}

/// <summary>
/// Plantillas de los adaptadores que se exportan o instalan en el juego. Se
/// incrustan como recursos para que el ejecutable no dependa de archivos sueltos
/// y para que la ruta del puente se rellene en el momento de generar el script.
/// </summary>
public static class BridgeScripts
{
    /// <summary>Texto que las plantillas sustituyen por la ruta del puente.</summary>
    public const string PathPlaceholder = "__KEYOVERLAY_BRIDGE_PATH__";

    /// <summary>Nombre del archivo que se instala en cada motor.</summary>
    public static string FileNameFor(BridgeEngine engine) => engine switch
    {
        BridgeEngine.Psych => "KeyOverlayBridge.lua",
        BridgeEngine.Codename => "KeyOverlayBridge.hx",
        BridgeEngine.VSlice => "KeyOverlayBridge.hxc",
        _ => throw new ArgumentOutOfRangeException(nameof(engine))
    };

    /// <summary>Extensión que se sugiere en el diálogo «Guardar como».</summary>
    public static string ExtensionFor(BridgeEngine engine) => engine switch
    {
        BridgeEngine.Psych => ".lua",
        BridgeEngine.Codename => ".hx",
        BridgeEngine.VSlice => ".hxc",
        _ => ".txt"
    };

    /// <summary>Nombre técnico que viaja en el JSON del puente.</summary>
    public static string EngineTagFor(BridgeEngine engine) => engine switch
    {
        BridgeEngine.Psych => "psych",
        BridgeEngine.Codename => "codename",
        BridgeEngine.VSlice => "vslice",
        _ => "unknown"
    };

    /// <summary>Etiqueta legible del motor («Psych Engine»…).</summary>
    public static string DisplayNameFor(BridgeEngine engine) => engine switch
    {
        BridgeEngine.Psych => "Psych Engine",
        BridgeEngine.Codename => "Codename Engine",
        BridgeEngine.VSlice => "FNF V-Slice",
        _ => "?"
    };

    /// <summary>
    /// Devuelve el texto del adaptador con la ruta del puente ya escrita. La ruta
    /// se escapa según el motor: en V-Slice debe ser relativa y con «/».
    /// </summary>
    public static string Build(BridgeEngine engine, string bridgePath)
    {
        ArgumentNullException.ThrowIfNull(bridgePath);

        string template = LoadTemplate(engine);

        // V-Slice necesita una ruta relativa y Codename usa el parser de Haxe,
        // que rechaza los escapes inválidos de las cadenas: en ambos se usan
        // barras normales, que Windows acepta sin problema.
        string path = engine is BridgeEngine.VSlice or BridgeEngine.Codename
            ? bridgePath.Replace('\\', '/')
            : bridgePath;

        return template.Replace(PathPlaceholder, path, StringComparison.Ordinal);
    }

    /// <summary>True si el texto parece uno de los adaptadores generados por la app.</summary>
    public static bool LooksLikeGeneratedScript(string? text) =>
        !string.IsNullOrEmpty(text) && text.Contains("KeyOverlay", StringComparison.OrdinalIgnoreCase);

    private static string LoadTemplate(BridgeEngine engine)
    {
        string resource = engine switch
        {
            BridgeEngine.Psych => "KeyOverlay.Core.Bridge.Scripts.KeyOverlayBridge_psych.lua",
            BridgeEngine.Codename => "KeyOverlay.Core.Bridge.Scripts.KeyOverlayBridge_codename.hx",
            BridgeEngine.VSlice => "KeyOverlay.Core.Bridge.Scripts.KeyOverlayBridge_vslice.hxc",
            _ => throw new ArgumentOutOfRangeException(nameof(engine))
        };

        var assembly = typeof(BridgeScripts).Assembly;
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Falta el recurso incrustado '{resource}'.");
        using var reader = new StreamReader(stream);

        return reader.ReadToEnd();
    }
}
