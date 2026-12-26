using System.Text.Json.Serialization;

namespace KeyOverlay.Core.Bridge;

/// <summary>
/// Cuándo se vuelve a avisar de un hito ya alcanzado. El aviso (toast) es la
/// imagen que aparece bajo el HUD de combo al llegar a 50, 100, 150…
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ComboToastRepeat
{
    /// <summary>Una sola vez por canción: si el combo cae y vuelve, no repite.</summary>
    PerSong,

    /// <summary>Cada vez que el combo alcanza el hito, aunque sea el mismo.</summary>
    Always,

    /// <summary>Se rearma cuando el combo baja del hito y vuelve a saltar al recuperarlo.</summary>
    AfterDrop
}

/// <summary>
/// Ajustes del aviso de hito (toast) del HUD de combo. La imagen es solo el
/// fondo o marco: encima se dibujan la palabra «COMBO» y el número con la
/// tipografía del HUD.
/// </summary>
public sealed class ComboToastSettings
{
    public const double MinWidth = 40;
    public const double MaxWidth = 1200;
    public const double DefaultWidth = 320;

    public const double MinSeconds = 0.4;
    public const double MaxSeconds = 8.0;
    public const double DefaultSeconds = 1.8;

    public const double MinOpacity = 0.05;
    public const double MaxOpacity = 1.0;
    public const double DefaultOpacity = 1.0;

    /// <summary>Tope defensivo de rutas guardadas en el perfil.</summary>
    public const int MaxPaths = 200;

    /// <summary>Activa el aviso al llegar a un hito del combo.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Archivos de imagen o carpetas que las contienen. Las carpetas se leen al
    /// aplicar el perfil; de ahí sale una imagen distinta en cada aviso.
    /// </summary>
    public List<string> Images { get; set; } = new();

    /// <summary>
    /// Posición horizontal en el overlay (px). Un valor negativo significa
    /// «automática», que lo coloca bajo el HUD de combo.
    /// </summary>
    public double X { get; set; } = AutoPosition;

    /// <summary>Posición vertical en el overlay (px). Negativo = automática.</summary>
    public double Y { get; set; } = AutoPosition;

    /// <summary>Valor de X/Y que pide colocar el aviso solo.</summary>
    public const double AutoPosition = -1;

    /// <summary>Ancho del aviso en píxeles del overlay.</summary>
    public double Width { get; set; } = DefaultWidth;

    /// <summary>Segundos que el aviso permanece visible (entrada y salida incluidas).</summary>
    public double Duration { get; set; } = DefaultSeconds;

    /// <summary>Opacidad del aviso (0..1).</summary>
    public double Opacity { get; set; } = DefaultOpacity;

    /// <summary>True para elegir una imagen al azar en cada aviso; false para la primera.</summary>
    public bool RandomImage { get; set; } = true;

    /// <summary>Cuándo se repite un hito ya avisado.</summary>
    public ComboToastRepeat Repeat { get; set; } = ComboToastRepeat.PerSong;
}

/// <summary>Escalera de hitos del combo: 50, 100, 150… y de 100 en 100 desde 400.</summary>
public static class ComboMilestones
{
    /// <summary>Primer hito que avisa.</summary>
    public const int First = 50;

    /// <summary>Paso mientras el combo es bajo (hasta <see cref="HighStepFrom"/>).</summary>
    public const int LowStep = 50;

    /// <summary>Último hito con paso de 50: 350.</summary>
    public const int HighStepFrom = 400;

    /// <summary>Paso a partir de <see cref="HighStepFrom"/>.</summary>
    public const int HighStep = 100;

    /// <summary>True si el combo alcanzado es un hito que merece aviso.</summary>
    public static bool IsMilestone(int combo)
    {
        if (combo < First) return false;
        int step = combo < HighStepFrom ? LowStep : HighStep;
        return combo % step == 0;
    }

    /// <summary>
    /// Hito más alto cruzado al pasar de <paramref name="previous"/> a
    /// <paramref name="current"/>, o null si no se cruzó ninguno.
    /// </summary>
    public static int? HighestCrossed(int previous, int current)
    {
        if (current <= previous) return null;

        int from = Math.Max(previous + 1, First);
        for (int value = current; value >= from; value--)
        {
            if (IsMilestone(value)) return value;
        }

        return null;
    }

    /// <summary>Todos los hitos cruzados al pasar de un combo a otro (de menor a mayor).</summary>
    public static IEnumerable<int> Crossed(int previous, int current)
    {
        if (current <= previous) yield break;

        for (int value = Math.Max(previous + 1, First); value <= current; value++)
        {
            if (IsMilestone(value)) yield return value;
        }
    }
}

/// <summary>
/// Decide qué hito debe avisar en cada actualización del combo. Guarda los ya
/// avisados para poder repetir (o no) según <see cref="ComboToastRepeat"/> y se
/// limpia al cambiar de canción o de sesión.
/// </summary>
public sealed class ComboToastTracker
{
    private readonly HashSet<int> _fired = new();
    private string _session = "";
    private int _lastCombo;
    private bool _hasSession;

    /// <summary>Hito que acaba de avisar (último devuelto por <see cref="Apply"/>).</summary>
    public int LastMilestone { get; private set; }

    /// <summary>Olvida los avisos acumulados (por ejemplo al reiniciar la canción).</summary>
    public void Reset()
    {
        _fired.Clear();
        _session = "";
        _lastCombo = 0;
        _hasSession = false;
        LastMilestone = 0;
    }

    /// <summary>
    /// Aplica el combo actual y devuelve el hito que debe avisarse ahora, o null
    /// si no toca aviso (sin cruce, hito ya avisado o combo a la baja).
    /// </summary>
    public int? Apply(int combo, string? session, ComboToastRepeat repeat)
    {
        string key = session ?? "";

        if (!_hasSession || !string.Equals(_session, key, StringComparison.Ordinal))
        {
            _hasSession = true;
            _session = key;
            _fired.Clear();
            _lastCombo = combo;
            return null;
        }

        if (combo <= 0)
        {
            _lastCombo = Math.Max(0, combo);
            if (repeat == ComboToastRepeat.Always) _fired.Clear();
            return null;
        }

        if (combo < _lastCombo && repeat == ComboToastRepeat.AfterDrop)
        {
            // Se rearma todo hito que quede por encima del combo actual.
            _fired.RemoveWhere(milestone => milestone > combo);
        }

        var crossed = new List<int>(ComboMilestones.Crossed(_lastCombo, combo));
        int? result = null;

        // Se recorre de mayor a menor para que un salto grande avise del hito más alto.
        for (int i = crossed.Count - 1; i >= 0 && result is null; i--)
        {
            int milestone = crossed[i];
            if (repeat != ComboToastRepeat.Always && _fired.Contains(milestone)) continue;
            result = milestone;
        }

        foreach (int milestone in crossed) _fired.Add(milestone);

        _lastCombo = combo;
        if (result is { } fired) LastMilestone = fired;
        return result;
    }
}

/// <summary>Elige la imagen del aviso entre las disponibles.</summary>
public static class ComboToastPicker
{
    /// <summary>
    /// Índice de la imagen a usar. Con una sola imagen siempre es 0; con varias y
    /// <paramref name="pickRandom"/> se evita repetir la anterior para que no salga dos
    /// veces seguidas la misma.
    /// </summary>
    public static int Pick(int count, bool pickRandom, Random random, int previous)
    {
        if (count <= 0) return -1;
        if (count == 1) return 0;
        if (!pickRandom) return previous < 0 || previous >= count ? count - 1 : previous;

        int index = random.Next(count - 1);
        if (previous >= 0 && previous < count && index >= previous) index++;
        return index;
    }
}
