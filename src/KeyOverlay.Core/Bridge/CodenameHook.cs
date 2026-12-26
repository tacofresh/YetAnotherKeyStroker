using System.Text;

namespace KeyOverlay.Core.Bridge;

/// <summary>
/// Enganche del puente dentro de un mod de Codename Engine. Esta build solo
/// ejecuta el <c>data/global.hx</c> del mod, así que el adaptador vive en
/// <c>data/scripts/</c> y el global solo lleva un bloque delimitado que lo
/// carga. El bloque se puede quitar sin tocar el resto del archivo del mod.
/// </summary>
public static class CodenameHook
{
    /// <summary>Ruta relativa del adaptador dentro del mod.</summary>
    public const string ScriptRelative = "data/scripts/KeyOverlayBridge.hx";

    /// <summary>Ruta relativa del archivo global que carga el adaptador.</summary>
    public const string GlobalRelative = "data/global.hx";

    /// <summary>Nombre del script sin extensión (lo que se pasa a <c>Paths.script</c>).</summary>
    private const string ScriptCall = "data/scripts/KeyOverlayBridge";

    /// <summary>Texto del bloque que se inserta en <c>global.hx</c>.</summary>
    public static string Block =>
        FnfGameInstaller.MarkBegin + "\n" +
        "import funkin.backend.scripting.Script;\n" +
        "var __koBridge = Script.create(Paths.script('" + ScriptCall + "'));\n" +
        "if (__koBridge != null) __koBridge.load();\n" +
        FnfGameInstaller.MarkEnd + "\n";

    /// <summary>True si el texto ya tiene el bloque de la app.</summary>
    public static bool HasBlock(string? text) =>
        !string.IsNullOrEmpty(text) &&
        text.Contains(FnfGameInstaller.MarkBegin, StringComparison.Ordinal) &&
        text.Contains(FnfGameInstaller.MarkEnd, StringComparison.Ordinal);

    /// <summary>
    /// Devuelve el texto con el bloque colocado justo después de los <c>import</c>
    /// iniciales (o al principio). Si ya había un bloque, se reemplaza en el sitio
    /// para no moverlo ni duplicarlo.
    /// </summary>
    public static string ApplyTo(string? text)
    {
        string source = text ?? "";

        if (HasBlock(source)) return ReplaceBlock(source);

        string block = Block;
        int insertAt = FirstNonImportOffset(source);

        if (insertAt <= 0) return block + source;

        // Un único salto de línea separa el bloque del código; RemoveFrom lo
        // quita de nuevo, así que quitar el bloque restaura el archivo original
        // carácter a carácter.
        string head = source[..insertAt];
        string tail = source[insertAt..];
        if (!head.EndsWith('\n')) head += "\n";

        return head + "\n" + block + tail;
    }

    /// <summary>Quita el bloque (y la copia de seguridad no se toca).</summary>
    public static string RemoveFrom(string? text)
    {
        if (string.IsNullOrEmpty(text) || !HasBlock(text)) return text ?? "";

        int begin = text.IndexOf(FnfGameInstaller.MarkBegin, StringComparison.Ordinal);
        int end = text.IndexOf(FnfGameInstaller.MarkEnd, StringComparison.Ordinal);
        if (begin < 0 || end < begin) return text;

        end += FnfGameInstaller.MarkEnd.Length;

        // El salto de línea final del bloque y, después, el separador que añadió
        // ApplyTo. Nunca más: las líneas en blanco del mod se respetan.
        end = SkipNewline(text, end);

        int start = begin;
        if (start > 0 && text[start - 1] == '\n') start--;

        return text[..start] + text[end..];
    }

    /// <summary>Salta un solo salto de línea (LF o CRLF) a partir de <paramref name="index"/>.</summary>
    private static int SkipNewline(string text, int index)
    {
        if (index < text.Length && text[index] == '\r') index++;
        if (index < text.Length && text[index] == '\n') index++;
        return index;
    }

    /// <summary>
    /// Inserta o repara el bloque en el <c>global.hx</c> del mod, creándolo si no
    /// existe. Antes de tocar un archivo ajeno se guarda una copia la primera vez.
    /// </summary>
    public static void EnsureInstalled(string modDirectory, ICollection<string> written)
    {
        ArgumentNullException.ThrowIfNull(modDirectory);
        ArgumentNullException.ThrowIfNull(written);

        string globalPath = Path.Combine(modDirectory, GlobalRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(globalPath)!);

        string? current = File.Exists(globalPath) ? File.ReadAllText(globalPath) : null;
        string original = current ?? "";
        string updated = ApplyTo(original);

        if (current is not null && string.Equals(updated, current, StringComparison.Ordinal))
            return; // Ya está: no se reescribe nada.

        if (current is not null) WriteBackupOnce(globalPath, original, written);

        File.WriteAllText(globalPath, updated, new UTF8Encoding(false));
        written.Add(globalPath);
    }

    /// <summary>Quita el bloque de <c>global.hx</c>; si queda vacío, borra el archivo.</summary>
    public static bool Uninstall(string modDirectory)
    {
        ArgumentNullException.ThrowIfNull(modDirectory);

        string globalPath = Path.Combine(modDirectory, GlobalRelative);
        if (!File.Exists(globalPath)) return false;

        string current = File.ReadAllText(globalPath);
        if (!HasBlock(current)) return false;

        string updated = RemoveFrom(current);

        if (string.IsNullOrWhiteSpace(updated.Trim()))
        {
            // El archivo era solo nuestro bloque: se puede borrar sin más.
            File.Delete(globalPath);
            return true;
        }

        File.WriteAllText(globalPath, updated, new UTF8Encoding(false));
        return true;
    }

    /// <summary>Ruta de la copia de seguridad del global del mod.</summary>
    public static string BackupPathFor(string globalPath) => globalPath + ".keyoverlay-backup";

    private static string ReplaceBlock(string source)
    {
        int begin = source.IndexOf(FnfGameInstaller.MarkBegin, StringComparison.Ordinal);
        int end = source.IndexOf(FnfGameInstaller.MarkEnd, StringComparison.Ordinal);
        if (begin < 0 || end < begin) return source;

        end += FnfGameInstaller.MarkEnd.Length;
        if (end < source.Length && source[end] == '\n') end++;

        return source[..begin] + Block + source[end..];
    }

    /// <summary>
    /// Posición justo después de la última línea de <c>import</c> inicial, para
    /// que el bloque quede después de los imports del mod y no los rompa.
    /// </summary>
    private static int FirstNonImportOffset(string source)
    {
        int offset = 0;
        int lineStart = 0;

        while (lineStart < source.Length)
        {
            int lineEnd = source.IndexOf('\n', lineStart);
            if (lineEnd < 0) break;

            string line = source[lineStart..lineEnd].Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
            {
                offset = lineEnd + 1;
                lineStart = lineEnd + 1;
                continue;
            }

            if (line.StartsWith("import ", StringComparison.Ordinal) ||
                line.StartsWith("package ", StringComparison.Ordinal))
            {
                offset = lineEnd + 1;
                lineStart = lineEnd + 1;
                continue;
            }

            break;
        }

        return offset;
    }

    private static void WriteBackupOnce(string globalPath, string original, ICollection<string> written)
    {
        string backup = BackupPathFor(globalPath);

        // Solo la primera vez: guardar la copia de seguridad de una versión ya
        // modificada por nosotros no serviría para revertir el mod.
        if (File.Exists(backup)) return;

        File.WriteAllText(backup, original, new UTF8Encoding(false));
        written.Add(backup);
    }
}
