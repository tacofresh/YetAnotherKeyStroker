using System.Diagnostics;
using System.Security;
using System.Text;

namespace KeyOverlay.Core.Bridge;

/// <summary>
/// Juego de FNF detectado en el sistema: proceso en ejecución, carpeta y motor
/// que se le supone. La detección es heurística (nombre del ejecutable y
/// estructura de carpetas), así que siempre se puede corregir a mano.
/// </summary>
public sealed record FnfGame
{
    /// <summary>Identificador del proceso si sigue abierto.</summary>
    public int ProcessId { get; init; }

    /// <summary>Nombre del ejecutable, p. ej. «PsychEngine.exe».</summary>
    public string ProcessName { get; init; } = "";

    /// <summary>Ruta completa del ejecutable (para deducir la carpeta del juego).</summary>
    public string ExecutablePath { get; init; } = "";

    /// <summary>Carpeta raíz del juego (la del ejecutable).</summary>
    public string GameDirectory { get; init; } = "";

    /// <summary>Motor detectado o <see cref="BridgeEngine.Unknown"/>.</summary>
    public BridgeEngine Engine { get; init; }

    /// <summary>Título de la ventana si el proceso estaba abierto.</summary>
    public string WindowTitle { get; init; } = "";

    /// <summary>True si el juego sigue en ejecución (no solo un .exe elegido a mano).</summary>
    public bool IsRunning { get; init; }

    /// <summary>Etiqueta para listas: «PsychEngine.exe — Psych Engine».</summary>
    public override string ToString()
    {
        string engine = Engine == BridgeEngine.Unknown ? "?" : BridgeScripts.DisplayNameFor(Engine);
        return $"{ProcessName} — {engine}";
    }
}

/// <summary>Resultado de instalar el adaptador dentro de la carpeta de un juego.</summary>
public sealed record BridgeInstallResult
{
    public bool Ok { get; init; }

    /// <summary>Ruta del archivo del puente que debe usar el overlay.</summary>
    public string BridgePath { get; init; } = "";

    /// <summary>Archivos escritos (rutas absolutas), en orden de creación.</summary>
    public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();

    /// <summary>Mensaje de error si <see cref="Ok"/> es false.</summary>
    public string Error { get; init; } = "";
}

/// <summary>
/// Lista los juegos abiertos y adivina su motor, y opcionalmente instala el
/// adaptador del puente en la carpeta correcta de cada motor.
/// </summary>
public static class FnfGameInstaller
{
    /// <summary>Carpeta que se crea dentro de <c>mods/</c> al instalar.</summary>
    public const string ModFolderName = "KeyOverlayBridge";

    /// <summary>Ruta relativa del archivo del puente dentro de V-Slice.</summary>
    public const string VSliceBridgeRelative = "mods/" + ModFolderName + "/keyoverlay-bridge.json";

    /// <summary>Inicio del bloque que la app inserta en archivos del mod.</summary>
    public const string MarkBegin = "// >>> KeyOverlayBridge (no borrar estos marcadores)";

    /// <summary>Fin del bloque que la app inserta en archivos del mod.</summary>
    public const string MarkEnd = "// <<< KeyOverlayBridge";

    // ---- Detección -------------------------------------------------------

    /// <summary>
    /// Procesos en ejecución con ventana visible. Los que no dejan leer la ruta
    /// del ejecutable se devuelven igualmente con la carpeta vacía.
    /// </summary>
    public static List<FnfGame> ListRunningGames()
    {
        var games = new List<FnfGame>();

        Process[] processes;
        try { processes = Process.GetProcesses(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return games;
        }

        foreach (var process in processes)
        {
            try
            {
                if (process.MainWindowHandle == IntPtr.Zero) continue;

                string title = process.MainWindowTitle;
                string name = SafeProcessName(process);
                string path = SafeExecutablePath(process);
                string directory = SafeDirectory(path);
                BridgeEngine engine = GuessEngine(name, directory);

                games.Add(new FnfGame
                {
                    ProcessId = process.Id,
                    ProcessName = name,
                    ExecutablePath = path,
                    GameDirectory = directory,
                    Engine = engine,
                    WindowTitle = title,
                    IsRunning = true
                });
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // El proceso se cerró mientras se leía.
            }
            finally
            {
                process.Dispose();
            }
        }

        // Los juegos de FNF primero y, dentro de ellos, los identificados delante.
        return games
            .OrderByDescending(g => g.Engine != BridgeEngine.Unknown)
            .ThenBy(g => g.ProcessName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Candidatos de FNF entre los procesos abiertos (motor conocido).</summary>
    public static List<FnfGame> ListRunningFnfGames() =>
        ListRunningGames().Where(g => g.Engine != BridgeEngine.Unknown).ToList();

    /// <summary>
    /// Construye un juego a partir de un .exe elegido a mano en el explorador.
    /// </summary>
    public static FnfGame FromExecutable(string executablePath)
    {
        string directory = SafeDirectory(executablePath);
        string name = Path.GetFileName(executablePath);

        return new FnfGame
        {
            ProcessName = name,
            ExecutablePath = executablePath,
            GameDirectory = directory,
            Engine = GuessEngine(name, directory),
            IsRunning = false
        };
    }

    /// <summary>
    /// Adivina el motor por el nombre del ejecutable y, si hace falta, por la
    /// estructura de carpetas (mods/, assets/, source/).
    /// </summary>
    public static BridgeEngine GuessEngine(string? processName, string? gameDirectory)
    {
        string name = (processName ?? "").ToLowerInvariant();

        if (name.Contains("psych")) return BridgeEngine.Psych;
        if (name.Contains("codename")) return BridgeEngine.Codename;

        if (Directory.Exists(gameDirectory ?? ""))
        {
            string dir = gameDirectory!;

            // Psych trae «mods» con «pack.json» y Lua; Codename usa «data/global.hx».
            if (File.Exists(Path.Combine(dir, "data", "global.hx"))) return BridgeEngine.Codename;

            string mods = Path.Combine(dir, "mods");
            if (Directory.Exists(mods))
            {
                try
                {
                    // V-Slice declara cada mod con _polymod_meta.json.
                    if (Directory.EnumerateFiles(mods, "_polymod_meta.json", SearchOption.AllDirectories).Any())
                        return BridgeEngine.VSlice;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Sin permiso: se resuelve solo con el nombre.
                }
            }

            if (name.Contains("funkin") || name.Contains("fnf")) return BridgeEngine.VSlice;
            if (Directory.Exists(Path.Combine(dir, "data")) && Directory.Exists(Path.Combine(dir, "songs")))
                return BridgeEngine.Codename;
            if (Directory.Exists(Path.Combine(dir, "mods")) && Directory.Exists(Path.Combine(dir, "assets")))
                return BridgeEngine.Psych;
        }

        if (name.Contains("funkin") || name.Contains("fnf")) return BridgeEngine.VSlice;
        return BridgeEngine.Unknown;
    }

    // ---- Rutas -----------------------------------------------------------

    /// <summary>
    /// Ruta del archivo del puente para un juego: dentro del juego en V-Slice
    /// (el sandbox no permite otra cosa) y en %APPDATA% en los demás motores.
    /// </summary>
    public static string BridgePathFor(FnfGame game)
    {
        ArgumentNullException.ThrowIfNull(game);

        if (game.Engine == BridgeEngine.VSlice && !string.IsNullOrEmpty(game.GameDirectory))
            return Path.Combine(game.GameDirectory, VSliceBridgeRelative.Replace('/', Path.DirectorySeparatorChar));

        return ComboBridgeFile.DefaultPath;
    }

    /// <summary>Ruta absoluta del <c>global.hx</c> del mod (separadores nativos).</summary>
    private static string CodenameGlobalPath(string modDirectory) =>
        Path.Combine(modDirectory, CodenameHook.GlobalRelative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Carpeta del mod que se crea dentro del juego, o vacío si no aplica.</summary>
    public static string ModDirectoryFor(FnfGame game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (string.IsNullOrEmpty(game.GameDirectory)) return "";

        // Codename carga los scripts globales de un mod ya cargado (autoload.txt),
        // no de una carpeta suelta, así que se usa el primer mod en marcha.
        if (game.Engine == BridgeEngine.Codename)
        {
            string? active = FindActiveCodenameMod(game.GameDirectory);
            return Path.Combine(game.GameDirectory, "mods", active ?? ModFolderName);
        }

        return game.Engine switch
        {
            BridgeEngine.Psych => Path.Combine(game.GameDirectory, "mods", ModFolderName),
            BridgeEngine.VSlice => Path.Combine(game.GameDirectory, "mods", ModFolderName),
            _ => ""
        };
    }

    /// <summary>
    /// Primer mod listado en <c>mods\autoload.txt</c> (o la única carpeta de
    /// <c>mods\</c> que trae <c>data</c>), que es donde Codename busca los scripts
    /// globales.
    /// </summary>
    public static string? FindActiveCodenameMod(string gameDirectory)
    {
        if (string.IsNullOrEmpty(gameDirectory)) return null;

        string mods = Path.Combine(gameDirectory, "mods");
        if (!Directory.Exists(mods)) return null;

        try
        {
            string autoload = Path.Combine(mods, "autoload.txt");
            if (File.Exists(autoload))
            {
                foreach (string line in File.ReadAllLines(autoload))
                {
                    string name = line.Trim();
                    if (name.Length == 0 || name.StartsWith('#')) continue;
                    if (Directory.Exists(Path.Combine(mods, name))) return name;
                }
            }

            foreach (string directory in Directory.EnumerateDirectories(mods))
            {
                string name = Path.GetFileName(directory);
                if (string.Equals(name, ModFolderName, StringComparison.OrdinalIgnoreCase)) continue;
                if (Directory.Exists(Path.Combine(directory, "data"))) return name;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sin permisos: se usa la carpeta propia.
        }

        return null;
    }

    /// <summary>Archivos que se escribirán al instalar (para mostrarlos antes).</summary>
    public static List<string> PlannedFiles(FnfGame game)
    {
        ArgumentNullException.ThrowIfNull(game);

        string mod = ModDirectoryFor(game);
        if (string.IsNullOrEmpty(mod)) return new List<string>();

        var files = new List<string>();
        string scriptName = BridgeScripts.FileNameFor(game.Engine);

        switch (game.Engine)
        {
            case BridgeEngine.Psych:
                files.Add(Path.Combine(mod, "scripts", scriptName));
                files.Add(Path.Combine(mod, "pack.json"));
                break;

            case BridgeEngine.Codename:
                // Esta build de Codename no lee data/globals: el adaptador va en
                // data/scripts y el global.hx del mod lo carga con un bloque.
                files.Add(Path.Combine(mod, "data", "scripts", scriptName));
                files.Add(CodenameGlobalPath(mod));
                break;

            case BridgeEngine.VSlice:
                files.Add(Path.Combine(mod, "scripts", scriptName));
                files.Add(Path.Combine(mod, "_polymod_meta.json"));
                break;
        }

        return files;
    }

    // ---- Instalación -----------------------------------------------------

    /// <summary>
    /// Escribe el adaptador en la carpeta del juego (y el archivo del puente en
    /// V-Slice) sin tocar más archivos que los de su propia carpeta de mod.
    /// </summary>
    /// <param name="game">Juego detectado.</param>
    /// <param name="repair">
    /// True para volver a escribir todo lo que falte o esté incompleto, aunque
    /// ya exista (por ejemplo, tras actualizar el mod o Codename).
    /// </param>
    public static BridgeInstallResult Install(FnfGame game, bool repair = false)
    {
        ArgumentNullException.ThrowIfNull(game);

        if (string.IsNullOrEmpty(game.GameDirectory) || !Directory.Exists(game.GameDirectory))
            return new BridgeInstallResult { Ok = false, Error = "No se encontró la carpeta del juego." };

        if (game.Engine == BridgeEngine.Unknown)
            return new BridgeInstallResult { Ok = false, Error = "No se pudo identificar el motor del juego." };

        // Instalar con el juego abierto no sirve: los scripts se leen al arrancar.
        if (game.Engine == BridgeEngine.Codename && IsProcessRunning(game))
        {
            return new BridgeInstallResult
            {
                Ok = false,
                BridgePath = BridgePathFor(game),
                Error = "Cierra el juego antes de instalar: Codename solo lee los scripts al arrancar."
            };
        }

        string bridgePath = BridgePathFor(game);
        var written = new List<string>();

        try
        {
            foreach (string file in PlannedFiles(game))
            {
                // El global.hx del mod lo gestiona CodenameHook: lleva un bloque
                // delimitado y no debe sobrescribirse a ciegas.
                if (game.Engine == BridgeEngine.Codename &&
                    file.EndsWith(CodenameHook.GlobalRelative.Replace('/', Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // En un arreglo solo se reescribe lo que falta o está vacío.
                if (repair && File.Exists(file) && new FileInfo(file).Length > 0) continue;

                string directory = Path.GetDirectoryName(file) ?? game.GameDirectory;
                Directory.CreateDirectory(directory);

                string content = file.EndsWith("_polymod_meta.json", StringComparison.OrdinalIgnoreCase)
                    ? BuildModMeta()
                    : file.EndsWith("pack.json", StringComparison.OrdinalIgnoreCase)
                        ? BuildPsychPack(game)
                        : BridgeScripts.Build(game.Engine, game.Engine == BridgeEngine.VSlice ? VSliceBridgeRelative : bridgePath);

                File.WriteAllText(file, content, new UTF8Encoding(false));
                written.Add(file);
            }

            if (game.Engine == BridgeEngine.Codename)
            {
                CodenameHook.EnsureInstalled(ModDirectoryFor(game), written);

                // Restos de la instalación anterior, que esta build no lee.
                string stale = Path.Combine(ModDirectoryFor(game), "data", "globals", BridgeScripts.FileNameFor(game.Engine));
                if (File.Exists(stale)) File.Delete(stale);
            }

            // En V-Slice el overlay necesita el archivo ya creado para mostrarlo activo.
            if (game.Engine == BridgeEngine.VSlice)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(bridgePath)!);
                if (!File.Exists(bridgePath)) File.WriteAllText(bridgePath, "{}", new UTF8Encoding(false));
            }

            return new BridgeInstallResult { Ok = true, BridgePath = bridgePath, Files = written };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return new BridgeInstallResult
            {
                Ok = false,
                BridgePath = bridgePath,
                Files = written,
                Error = ex.Message
            };
        }
    }

    private static string BuildModMeta() =>
        "{\n" +
        "  \"title\": \"KeyOverlay Combo Bridge\",\n" +
        "  \"description\": \"Escribe combo, fallos y precisión para el HUD de YetAnotherKeyStroker.\",\n" +
        "  \"contributors\": [\n" +
        "    {\n" +
        "      \"name\": \"YetAnotherKeyStroker\"\n" +
        "    }\n" +
        "  ],\n" +
        "  \"api_version\": \"0.8.0\",\n" +
        "  \"mod_version\": \"1.0.0\",\n" +
        "  \"license\": \"MIT\"\n" +
        "}\n";

    /// <summary>
    /// <c>pack.json</c> de Psych: sin él la carpeta no aparece en la lista de mods
    /// y sus scripts nunca se cargan. El color es el morado del HUD.
    /// </summary>
    private static string BuildPsychPack(FnfGame game) =>
        "{\n" +
        "  \"name\": \"KeyOverlay Combo Bridge\",\n" +
        "  \"description\": \"Escribe combo, fallos y precisión para el HUD de YetAnotherKeyStroker.\",\n" +
        "  \"restart\": false,\n" +
        "  \"color\": \"#FF7A5CFF\"\n" +
        "}\n";

    // ---- Utilidades ------------------------------------------------------

    /// <summary>True si el proceso del juego detectado sigue abierto.</summary>
    public static bool IsProcessRunning(FnfGame game)
    {
        ArgumentNullException.ThrowIfNull(game);

        if (game.IsRunning && game.ProcessId > 0)
        {
            try { using var open = Process.GetProcessById(game.ProcessId); return true; }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
        }

        string name = Path.GetFileNameWithoutExtension(game.ExecutablePath);
        if (string.IsNullOrEmpty(name)) name = game.ProcessName;
        if (string.IsNullOrEmpty(name)) return false;

        try
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                process.Dispose();
                return true;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }

        return false;
    }

    private static string SafeProcessName(Process process)
    {
        try { return process.ProcessName; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { return "?"; }
    }

    private static string SafeExecutablePath(Process process)
    {
        try { return process.MainModule?.FileName ?? ""; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
                                       or UnauthorizedAccessException or NotSupportedException)
        {
            // Proceso de otra sesión o protegido: solo se puede usar el nombre.
            return "";
        }
    }

    private static string SafeDirectory(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return "";

        try { return Path.GetDirectoryName(executablePath) ?? ""; }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException) { return ""; }
    }
}
