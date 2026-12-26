using System.Windows.Media;

namespace KeyOverlay.App.Rendering;

/// <summary>
/// Resuelve el tipo de letra elegido en el perfil. Un nombre vacío significa
/// «la fuente por defecto» y un nombre que ya no esté instalado cae en ella,
/// de modo que un perfil hecho en otro PC nunca rompe el dibujado.
/// </summary>
public static class FontChoice
{
    /// <summary>Nombre de la fuente por defecto de cada parte.</summary>
    public const string LabelDefault = "Segoe UI";

    public const string FooterDefault = "Segoe UI";

    public const string ComboNumberDefault = "Consolas";

    public const string ComboStatsDefault = "Segoe UI";

    /// <summary>Devuelve la fuente pedida o la de reserva si no es utilizable.</summary>
    public static FontFamily Resolve(string? requested, FontFamily fallback)
    {
        if (string.IsNullOrWhiteSpace(requested)) return fallback;

        string name = requested.Trim();
        try
        {
            var family = new FontFamily(name);
            // Un nombre que no existe no lanza: WPF lo sustituye en silencio por
            // la fuente global. Comprobamos que de verdad esté instalada.
            if (IsInstalled(name)) return family;
        }
        catch (ArgumentException)
        {
            // Nombre con caracteres no válidos: se usa la de reserva.
        }

        return fallback;
    }

    /// <summary>Fuente pedida o la indicada por nombre (siempre existe al ser del sistema).</summary>
    public static FontFamily Resolve(string? requested, string fallbackName) =>
        Resolve(requested, new FontFamily(fallbackName));

    /// <summary>True si Windows tiene instalada esa familia (comparación sin distinguir mayúsculas).</summary>
    public static bool IsInstalled(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;

        foreach (var family in Families())
        {
            if (string.Equals(family.Source, name.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;

            foreach (var localized in family.FamilyNames.Values)
            {
                if (string.Equals(localized, name.Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    /// <summary>Lista ordenada de fuentes instaladas, para los desplegables.</summary>
    public static IReadOnlyList<string> InstalledNames()
    {
        var names = new List<string>();
        foreach (var family in Families())
        {
            string name = family.Source;
            if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
        }

        names.Sort(StringComparer.CurrentCultureIgnoreCase);
        return names;
    }

    /// <summary>
    /// Familias instaladas ordenadas por nombre. Se leen una sola vez porque
    /// enumerar las fuentes del sistema es lento y el panel abre varias listas.
    /// </summary>
    public static IReadOnlyList<FontFamily> InstalledFamilies()
    {
        var list = new List<FontFamily>();
        foreach (var family in Families())
        {
            if (!string.IsNullOrWhiteSpace(family.Source)) list.Add(family);
        }

        list.Sort((a, b) => string.Compare(a.Source, b.Source, StringComparison.CurrentCultureIgnoreCase));
        return list;
    }

    private static List<FontFamily> Families()
    {
        _families ??= new List<FontFamily>(Fonts.SystemFontFamilies.Where(f => f.FamilyNames.Count > 0));
        return _families;
    }

    private static List<FontFamily>? _families;
}
