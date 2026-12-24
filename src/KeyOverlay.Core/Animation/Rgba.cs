using System.Globalization;

namespace KeyOverlay.Core.Animation;

/// <summary>
/// Color RGBA independiente de WPF (el core no referencia PresentationCore, así
/// la lógica de animación se puede testear sin UI). Canales normalizados 0..1.
/// </summary>
public readonly record struct Rgba(float R, float G, float B, float A)
{
    public static readonly Rgba Transparent = new(0, 0, 0, 0);
    public static readonly Rgba White = new(1, 1, 1, 1);
    public static readonly Rgba Black = new(0, 0, 0, 1);

    /// <summary>
    /// Acepta <c>#RGB</c>, <c>#RRGGBB</c> y <c>#AARRGGBB</c> (convención WPF).
    /// Cualquier entrada inválida devuelve <paramref name="fallback"/>.
    /// </summary>
    public static Rgba Parse(string? text, Rgba fallback) =>
        TryParse(text, out var color) ? color : fallback;

    /// <summary>Versión que informa si el texto era un color válido.</summary>
    public static bool TryParse(string? text, out Rgba color)
    {
        color = Transparent;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var s = text.Trim();
        if (s.StartsWith('#')) s = s[1..];

        switch (s.Length)
        {
            case 3:
            {
                if (!TryHex(s[0], out var r) || !TryHex(s[1], out var g) || !TryHex(s[2], out var b))
                    return false;
                color = new Rgba(r, g, b, 1f);
                return true;
            }
            case 6:
            {
                if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
                    return false;
                color = new Rgba(
                    ((rgb >> 16) & 0xFF) / 255f,
                    ((rgb >> 8) & 0xFF) / 255f,
                    (rgb & 0xFF) / 255f,
                    1f);
                return true;
            }
            case 8:
            {
                if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var argb))
                    return false;
                color = new Rgba(
                    ((argb >> 16) & 0xFF) / 255f,
                    ((argb >> 8) & 0xFF) / 255f,
                    (argb & 0xFF) / 255f,
                    ((argb >> 24) & 0xFF) / 255f);
                return true;
            }
            default:
                return false;
        }

        static bool TryHex(char c, out float value)
        {
            int v = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'a' and <= 'f' => c - 'a' + 10,
                >= 'A' and <= 'F' => c - 'A' + 10,
                _ => -1
            };

            if (v < 0)
            {
                value = 0;
                return false;
            }

            value = (v * 17) / 255f; // 0x0 -> 0.0, 0xF -> 1.0
            return true;
        }
    }

    public Rgba WithAlpha(float alpha) => this with { A = Math.Clamp(alpha, 0f, 1f) };

    public Rgba Scale(float factor) => new(
        Math.Clamp(R * factor, 0f, 1f),
        Math.Clamp(G * factor, 0f, 1f),
        Math.Clamp(B * factor, 0f, 1f),
        A);

    /// <summary>Interpolación lineal componente a componente (incluida alfa).</summary>
    public static Rgba Lerp(Rgba a, Rgba b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new Rgba(
            a.R + (b.R - a.R) * t,
            a.G + (b.G - a.G) * t,
            a.B + (b.B - a.B) * t,
            a.A + (b.A - a.A) * t);
    }

    public override string ToString() =>
        $"#{ToByte(A):X2}{ToByte(R):X2}{ToByte(G):X2}{ToByte(B):X2}";

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
}
