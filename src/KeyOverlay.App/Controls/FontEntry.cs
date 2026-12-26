using System.Windows.Media;

namespace KeyOverlay.App.Controls;

/// <summary>
/// Un renglón de los desplegables de tipografía. <see cref="Name"/> vacío es la
/// entrada «Predeterminada»: el perfil guarda "" y el dibujado usa su fuente de
/// siempre. <see cref="Display"/> es el texto visible y <see cref="Family"/> la
/// fuente con la que se dibuja el renglón.
/// </summary>
public sealed class FontEntry
{
    public FontEntry(string name, string display, FontFamily family)
    {
        Name = name;
        Display = display;
        Family = family;
    }

    /// <summary>Nombre guardado en el perfil; vacío = fuente por defecto.</summary>
    public string Name { get; }

    /// <summary>Texto visible en el desplegable.</summary>
    public string Display { get; }

    /// <summary>Fuente del renglón. Una familia sin glifos cae en la legible.</summary>
    public FontFamily Family { get; }

    public override string ToString() => Display;
}
