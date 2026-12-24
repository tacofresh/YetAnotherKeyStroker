using KeyOverlay.Core.Models;

namespace KeyOverlay.Core.Storage;

/// <summary>Layouts de fábrica (4K, 7K, WASD, DFJK, ZXNM).</summary>
public static class FactoryPresets
{
    private const string Cyan = "#FF53D8FF";
    private const string Magenta = "#FFFF4FD8";
    private const string Amber = "#FFFFC145";
    private const string Lime = "#FF7BF582";
    private const string Violet = "#FFB07CFF";
    private const string Coral = "#FFFF6B6B";
    private const string Ice = "#FF9FE8FF";

    public static IEnumerable<OverlayProfile> All()
    {
        yield return Dfjk();
        yield return Wasd();
        yield return Zxnm();
        yield return FourKey();
        yield return SevenKey();
    }

    public static OverlayProfile Dfjk() => Build(
        "DFJK",
        rows: [KeyRow("D", "F", "J", "K")],
        colors: [Cyan, Magenta, Magenta, Cyan],
        mode: AnimationMode.ScrollingLane);

    public static OverlayProfile Wasd() => Build(
        "WASD",
        rows: [KeyRow("W"), KeyRow("A", "S", "D")],
        colors: [Amber],
        mode: AnimationMode.PulseGlow);

    public static OverlayProfile Zxnm() => Build(
        "ZXNM",
        rows: [KeyRow("Z", "X", "N", "M")],
        colors: [Lime, Violet, Violet, Lime],
        mode: AnimationMode.ScalePopRipple);

    public static OverlayProfile FourKey() => Build(
        "4K",
        rows: [KeyRow("D", "F", "J", "K")],
        colors: [Ice, Ice, Ice, Ice],
        mode: AnimationMode.ScrollingLane);

    public static OverlayProfile SevenKey() => Build(
        "7K",
        rows: [KeyRow("S", "D", "F", "Space", "J", "K", "L")],
        colors: [Coral, Amber, Lime, Ice, Lime, Amber, Coral],
        mode: AnimationMode.ScrollingLane);

    // ---- Generador de modos de juego (1K..12K) ----

    /// <summary>Columnas hacia fuera desde el centro. El primer elemento es el más interno.</summary>
    private static readonly string[] LeftColumns = ["F", "D", "S", "A", "G", "Q"];
    private static readonly string[] RightColumns = ["J", "K", "L", ";", "H", "P"];

    /// <summary>Paleta simétrica: el centro brilla distinto para leer el eje de un vistazo.</summary>
    private static readonly string[] Ramp = [Coral, Amber, Lime, Ice, Violet];

    /// <summary>
    /// Layout para un modo de juego de N columnas (1..12). Los modos impares usan
    /// Space en el centro, que es la distribución estándar de FNF / osu!mania.
    /// </summary>
    public static OverlayProfile GameMode(int columns)
    {
        columns = Math.Clamp(columns, 1, 12);

        var labels = new List<string>(columns);
        int pairs = columns / 2;
        bool hasSpace = columns % 2 == 1;

        // Se recorre la paleta de fuera hacia dentro para que todas las columnas
        // interiores del mismo ancho compartan color simétrico.
        for (int i = pairs - 1; i >= 0; i--)
            labels.Add(LeftColumns[i % LeftColumns.Length]);

        if (hasSpace) labels.Add("Space");

        for (int i = pairs - 1; i >= 0; i--)
            labels.Add(RightColumns[i % RightColumns.Length]);

        var colors = new string[labels.Count];
        double mid = (labels.Count - 1) / 2.0;
        for (int i = 0; i < labels.Count; i++)
        {
            // Distancia al centro redondeada → color idéntico a izquierda y derecha.
            int distance = (int)Math.Round(Math.Abs(i - mid));
            colors[i] = Ramp[Math.Min(distance, Ramp.Length - 1)];
        }

        var profile = Build($"{columns}K", rows: [labels.ToArray()], colors: colors,
            mode: AnimationMode.ScrollingLane);

        // Las teclas de modo son más estrechas que altas, como en un arcade real.
        foreach (var key in profile.Keys)
        {
            key.X = Math.Round(key.X);
            key.Height = 72;
        }

        profile.KeyScale = 1.0;
        return profile;
    }

    /// <summary>Construye un perfil en cuadrícula a partir de filas de etiquetas.</summary>
    private static OverlayProfile Build(
        string name,
        string[][] rows,
        string[] colors,
        AnimationMode mode,
        double keyWidth = 64,
        double keyHeight = 64,
        double gap = 10)
    {
        var profile = new OverlayProfile
        {
            Name = name,
            ResetHotkey = "Ctrl+Alt+R",
            Animation = new AnimationSettings
            {
                Mode = mode,
                TargetFps = 120
            }
        };

        int colorIndex = 0;
        for (int r = 0; r < rows.Length; r++)
        {
            var row = rows[r];
            for (int c = 0; c < row.Length; c++)
            {
                var label = row[c];
                int vk = Input.VirtualKeys.Parse(label);
                if (vk <= 0) continue;

                // Centrar cada fila respecto a la fila más ancha.
                int widest = rows.Max(x => x.Length);
                double rowOffset = (widest - row.Length) * (keyWidth + gap) / 2.0;

                profile.Keys.Add(new KeyBinding
                {
                    VirtualKey = vk,
                    Label = label,
                    Color = colors.Length == 0 ? Cyan : colors[colorIndex++ % colors.Length],
                    X = rowOffset + c * (keyWidth + gap),
                    Y = r * (keyHeight + gap),
                    Width = keyWidth,
                    Height = keyHeight,
                    CornerRadius = 12
                });
            }
        }

        return profile;
    }

    private static string[] KeyRow(params string[] labels) => labels;
}
