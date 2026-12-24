using System.Windows.Media;

namespace KeyOverlay.App.Rendering;

/// <summary>Conversión entre el color del core (independiente de UI) y WPF.</summary>
internal static class ColorInterop
{
    public static Color ToColor(Core.Animation.Rgba c) => Color.FromArgb(
        ToByte(c.A), ToByte(c.R), ToByte(c.G), ToByte(c.B));

    public static SolidColorBrush ToBrush(Core.Animation.Rgba c)
    {
        var brush = new SolidColorBrush(ToColor(c));
        brush.Freeze();
        return brush;
    }

    /// <summary>Brush mutable para animar un solo componente sin reasignar el Fill.</summary>
    public static SolidColorBrush ToBrushMutable(Core.Animation.Rgba c) => new(ToColor(c));

    public static Color Parse(string? text, Color fallback) => ToColor(
        Core.Animation.Rgba.Parse(text, new Core.Animation.Rgba(
            fallback.R / 255f, fallback.G / 255f, fallback.B / 255f, fallback.A / 255f)));

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
}
