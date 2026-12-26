using System.IO;
using System.Windows.Media.Imaging;

namespace KeyOverlay.App.Rendering;

/// <summary>
/// Traduce la lista de rutas del aviso de hito (archivos sueltos o carpetas) a
/// imágenes listas para pintar. Las carpetas se exploran sin recursión y solo se
/// cachea una imagen decodificada por archivo, así cambiar de hito no vuelve a
/// leer el disco. No usa diálogos ni WPF fuera del hilo de UI.
/// </summary>
internal sealed class ToastImageStore
{
    private static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };

    /// <summary>Tope de imágenes por carpeta para no bloquear con miles de archivos.</summary>
    private const int MaxFilesPerFolder = 500;

    private readonly Dictionary<string, Cached> _cache = new(StringComparer.OrdinalIgnoreCase);
    private string[] _paths = Array.Empty<string>();

    /// <summary>Rutas efectivas (solo archivos existentes) de la última carga.</summary>
    public IReadOnlyList<string> Paths => _paths;

    /// <summary>Cantidad de imágenes disponibles.</summary>
    public int Count => _paths.Length;

    /// <summary>
    /// Recalcula la lista de archivos desde la configuración. Devuelve true si la
    /// lista cambió respecto a la anterior.
    /// </summary>
    public bool Load(IEnumerable<string>? configured)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string? raw in configured ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;

            string path;
            try
            {
                path = Path.GetFullPath(Environment.ExpandEnvironmentVariables(raw.Trim()));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            try
            {
                if (Directory.Exists(path))
                {
                    foreach (string file in EnumerateFolder(path))
                    {
                        if (seen.Add(file)) found.Add(file);
                    }
                }
                else if (File.Exists(path) && IsImage(path))
                {
                    if (seen.Add(path)) found.Add(path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Carpeta protegida o desconectada: se ignora y se sigue con las demás.
            }
        }

        found.Sort(StringComparer.OrdinalIgnoreCase);

        bool changed = found.Count != _paths.Length;
        if (!changed)
        {
            for (int i = 0; i < found.Count; i++)
            {
                if (!string.Equals(found[i], _paths[i], StringComparison.OrdinalIgnoreCase))
                {
                    changed = true;
                    break;
                }
            }
        }

        _paths = found.ToArray();
        PruneCache();
        return changed;
    }

    /// <summary>
    /// Decodifica la imagen del índice dado, o null si no se puede leer. Las
    /// imágenes ya cargadas se devuelven desde caché.
    /// </summary>
    public BitmapSource? Get(int index)
    {
        if (index < 0 || index >= _paths.Length) return null;

        string path = _paths[index];
        if (_cache.TryGetValue(path, out var cached)) return cached.Image;

        BitmapSource? image = null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            image = bitmap;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException
                                       or UnauthorizedAccessException or System.Security.SecurityException)
        {
            image = null;
        }

        _cache[path] = new Cached(image);
        return image;
    }

    private static IEnumerable<string> EnumerateFolder(string folder)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System
        };

        int count = 0;
        foreach (string file in Directory.EnumerateFiles(folder, "*", options).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            if (!IsImage(file)) continue;
            yield return file;
            if (++count >= MaxFilesPerFolder) yield break;
        }
    }

    private static bool IsImage(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private void PruneCache()
    {
        if (_cache.Count <= _paths.Length) return;

        var live = new HashSet<string>(_paths, StringComparer.OrdinalIgnoreCase);
        var dead = _cache.Keys.Where(key => !live.Contains(key)).ToList();
        foreach (string key in dead) _cache.Remove(key);
    }

    private readonly record struct Cached(BitmapSource? Image);
}
