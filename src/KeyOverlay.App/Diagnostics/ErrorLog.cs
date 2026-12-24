using System.IO;
using System.Text;

namespace KeyOverlay.App.Diagnostics;

/// <summary>
/// Registro de errores en texto plano. No usa ningún paquete externo a propósito:
/// el proyecto se queda en WPF puro. Escribe siempre en
/// <c>%APPDATA%\KeyOverlay\error.log</c> y jamás lanza: si el registro falla, el
/// fallo original sigue siendo el que importa.
/// </summary>
internal static class ErrorLog
{
    private const long MaxBytes = 512 * 1024;

    public static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "KeyOverlay",
        "error.log");

    /// <summary>
    /// Añade una entrada con la excepción completa (tipo, mensaje, pila y
    /// excepciones internas) y devuelve la ruta del archivo para citarla en el diálogo.
    /// </summary>
    public static string Write(string source, Exception? exception)
    {
        try
        {
            string? directory = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            RotateIfTooBig();

            var builder = new StringBuilder();
            builder.Append("==== ")
                   .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
                   .Append("  [").Append(source).Append("] ====")
                   .AppendLine();
            builder.Append(exception?.ToString() ?? "(sin excepción)").AppendLine();
            builder.AppendLine();

            File.AppendAllText(Path, builder.ToString(), Encoding.UTF8);
        }
        catch
        {
            // Un fallo al registrar no debe tapar el fallo que se está reportando.
        }

        return Path;
    }

    /// <summary>Recorta el archivo cuando crece demasiado para que no crezca sin fin.</summary>
    private static void RotateIfTooBig()
    {
        var info = new FileInfo(Path);
        if (!info.Exists || info.Length < MaxBytes) return;

        string backup = Path + ".old";
        File.Delete(backup);
        File.Move(Path, backup);
    }
}
