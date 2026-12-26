namespace KeyOverlay.Core.Animation;

/// <summary>
/// Color en HSV: tono en grados (0..360, se normaliza), saturación y brillo
/// (0..1, se recortan). El alfa no forma parte de HSV: se conserva aparte y se
/// vuelve a aplicar con <see cref="ToRgba"/>.
///
/// Vive en el core para que la rueda de color del panel y las pruebas de humo
/// compartan la misma conversión, sin depender de WPF.
/// </summary>
public readonly record struct HsvColor
{
    public HsvColor(double hue, double saturation, double value)
    {
        H = NormalizeHue(hue);
        S = Math.Clamp(saturation, 0, 1);
        V = Math.Clamp(value, 0, 1);
    }

    /// <summary>Tono en grados, siempre en [0, 360).</summary>
    public double H { get; }

    /// <summary>Saturación en [0, 1].</summary>
    public double S { get; }

    /// <summary>Brillo (value) en [0, 1].</summary>
    public double V { get; }

    /// <summary>Convierte un color RGBA a HSV (el alfa no se tiene en cuenta).</summary>
    public static HsvColor FromRgba(Rgba c)
    {
        double r = c.R, g = c.G, b = c.B;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        double hue = 0;
        if (delta > 0.00001)
        {
            if (max == r) hue = 60 * (((g - b) / delta) % 6);
            else if (max == g) hue = 60 * (((b - r) / delta) + 2);
            else hue = 60 * (((r - g) / delta) + 4);
        }

        double saturation = max <= 0 ? 0 : delta / max;
        return new HsvColor(hue, saturation, max);
    }

    /// <summary>Convierte este HSV a RGBA con el alfa indicado (por defecto opaco).</summary>
    public Rgba ToRgba(float alpha = 1f)
    {
        double c = V * S;
        double hh = H / 60.0;
        double x = c * (1 - Math.Abs(hh % 2 - 1));

        (double r, double g, double b) = hh switch
        {
            < 1 => (c, x, 0d),
            < 2 => (x, c, 0d),
            < 3 => (0d, c, x),
            < 4 => (0d, x, c),
            < 5 => (x, 0d, c),
            _ => (c, 0d, x)
        };

        double m = V - c;
        return new Rgba(
            (float)Math.Clamp(r + m, 0, 1),
            (float)Math.Clamp(g + m, 0, 1),
            (float)Math.Clamp(b + m, 0, 1),
            Math.Clamp(alpha, 0f, 1f));
    }

    private static double NormalizeHue(double hue)
    {
        if (!double.IsFinite(hue)) return 0;
        double h = hue % 360;
        return h < 0 ? h + 360 : h;
    }
}
