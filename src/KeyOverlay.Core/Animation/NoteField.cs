using KeyOverlay.Core.Models;

namespace KeyOverlay.Core.Animation;

/// <summary>Nota activa del visualizador: viaja de 0 a 1 a lo largo de su recorrido.</summary>
public sealed class NoteState
{
    public int Id { get; init; }
    public int VirtualKey { get; init; }
    public Rgba Color { get; init; }

    /// <summary>Tiempo desde que nació (segundos).</summary>
    public float Elapsed { get; internal set; }

    /// <summary>Avance por la franja: 0 = borde de la tecla, 1 = final del recorrido.</summary>
    public float Progress { get; internal set; }

    /// <summary>Opacidad final (ya incluye <see cref="AnimationSettings.NoteOpacity"/>).</summary>
    public float Opacity { get; internal set; }

    /// <summary>Escala relativa: «pop» al nacer y encogido al final.</summary>
    public float Scale { get; internal set; } = 1f;

    /// <summary>Distancia total que recorre la nota (px) hasta desvanecerse del todo.</summary>
    public double Travel { get; internal set; }

    // ---- Notas largas (tecla mantenida) ----

    /// <summary>
    /// True en notas que representan una pulsación larga: mientras la tecla
    /// siga pulsada la estela crece desde el borde de la tecla.
    /// </summary>
    public bool IsSustain { get; internal set; }

    /// <summary>True mientras la tecla que originó la nota larga sigue pulsada.</summary>
    public bool IsHeld { get; internal set; }

    /// <summary>Distancia (px) desde el ancla hasta el borde delantero de la nota.</summary>
    public double HeadOffset { get; internal set; }

    /// <summary>Longitud visible (px) de la estela; en notas largas crece con la pulsación.</summary>
    public double SpanLength { get; internal set; }

    // Estado interno de la nota larga.
    internal double BaseLength { get; set; }
    internal double ReleaseLength { get; set; }
    internal float ReleaseElapsed { get; set; }
    internal float ReleaseDuration { get; set; }
}

/// <summary>
/// Simulación sin UI de las notas que salen al pulsar cada tecla. Cada nota
/// recorre una franja de altura <see cref="BandHeight"/> a la velocidad
/// configurada: la vida dura lo que tarda en cruzar la franja (~0,8 s), con
/// fundido de entrada, desvanecido y encogido al final. El render WPF solo lee
/// <see cref="Notes"/> y coloca cada elemento según <see cref="NoteState.Progress"/>.
///
/// Al mantener una tecla pulsada:
/// - En estilos con estela (Píldora y Cometa) la nota se sostiene: su estela
///   crece desde el borde de la tecla hasta llenar la franja, y al soltar se
///   suelta, avanza y se desvanece.
/// - En el resto de estilos el chorro continuo lo gestiona la capa de render,
///   que lanza notas normales a intervalos de <see cref="StreamInterval"/>.
/// </summary>
public sealed class NoteField
{
    /// <summary>Segundos que una nota tarda en cruzar la franja a velocidad nominal.</summary>
    public const double TravelSeconds = 0.8;

    public const double MinBand = 96;
    public const double MaxBand = 280;

    /// <summary>Límites de la altura manual del área de notas (px).</summary>
    public const double MinManualBand = 96;
    public const double MaxManualBand = 600;

    /// <summary>Intervalo entre notas del chorro continuo de una tecla mantenida (s).</summary>
    public const double StreamInterval = 0.12;

    private const int MaxNotes = 240;

    private readonly List<NoteState> _notes = new();
    private readonly Dictionary<int, int> _held = new();
    private int _nextId;

    public IReadOnlyList<NoteState> Notes => _notes;

    /// <summary>Estilos con estela que estiran la nota mientras se mantiene la tecla.</summary>
    public static bool UsesSustain(NoteStyle style) =>
        style is NoteStyle.Pill or NoteStyle.Comet;

    public static double Speed(AnimationSettings settings)
    {
        double speed = settings.NoteSpeed;
        return double.IsFinite(speed) ? Math.Clamp(speed, 20, 900) : 180;
    }

    /// <summary>Altura automática de la franja: crece con la velocidad (0,8 s de recorrido).</summary>
    public static double AutoBandHeight(AnimationSettings settings) =>
        Math.Clamp(Speed(settings) * TravelSeconds, MinBand, MaxBand);

    /// <summary>
    /// Altura del área de notas: la fijada a mano en píxeles si es mayor que 0,
    /// o la automática según la velocidad. Las notas recorren esta distancia y
    /// su vida es altura / velocidad.
    /// </summary>
    public static double BandHeight(AnimationSettings settings)
    {
        double configured = settings.NoteBandHeight;
        return double.IsFinite(configured) && configured > 0
            ? Math.Clamp(configured, MinManualBand, MaxManualBand)
            : AutoBandHeight(settings);
    }

    /// <summary>Vida de una nota (segundos) con la velocidad actual.</summary>
    public static double Lifetime(AnimationSettings settings) =>
        BandHeight(settings) / Speed(settings);

    /// <summary>Vida de una nota concreta según la distancia que tenga que recorrer.</summary>
    public static double Lifetime(NoteState note, AnimationSettings settings) =>
        note.Travel / Speed(settings);

    /// <summary>
    /// Lanza una nota nueva desde la tecla indicada. <paramref name="travel"/> es
    /// la distancia visible hasta el borde de la ventana; si se omite o no es
    /// válida se usa la franja completa (<see cref="BandHeight"/>). Así una nota
    /// siempre termina de desvanecerse antes de salir recortada por la ventana.
    /// </summary>
    public NoteState Spawn(int virtualKey, Rgba color, AnimationSettings settings, double travel = double.NaN)
    {
        var note = NewNote(virtualKey, color, settings, travel);
        RefreshNote(note, settings);
        _notes.Add(note);
        return note;
    }

    /// <summary>
    /// Lanza una nota larga ligada a la tecla: nace con su estela mínima y
    /// crece mientras la tecla siga pulsada (hasta <paramref name="travel"/>).
    /// Hay que llamar a <see cref="ReleaseHeld"/> al soltar la tecla.
    /// </summary>
    public NoteState SpawnSustain(int virtualKey, Rgba color, AnimationSettings settings, double travel = double.NaN)
    {
        // Si por cualquier motivo llegaba una pulsación sin su release, se
        // suelta la nota anterior para que no quede colgada en la tecla.
        if (_held.TryGetValue(virtualKey, out int oldId))
            ReleaseNote(oldId, settings);

        var note = NewNote(virtualKey, color, settings, travel, sustain: true);
        double size = double.IsFinite(settings.NoteSize) ? Math.Clamp(settings.NoteSize, 6, 40) : 14;
        double baseLength = settings.NoteStyle == NoteStyle.Comet ? size * 3.4 : size * 0.78;
        note.BaseLength = Math.Min(note.Travel, Math.Max(2, baseLength));
        note.IsHeld = true;
        note.SpanLength = note.BaseLength;
        note.HeadOffset = note.BaseLength;

        RefreshNote(note, settings);
        _notes.Add(note);
        _held[virtualKey] = note.Id;
        return note;
    }

    /// <summary>
    /// Suelta la nota larga de la tecla: deja de crecer, avanza por la franja
    /// conservando su estela y se desvanece. Sin nota larga activa no hace nada.
    /// </summary>
    public void ReleaseHeld(int virtualKey, AnimationSettings settings)
    {
        if (_held.Remove(virtualKey, out int id)) ReleaseNote(id, settings);
    }

    private void ReleaseNote(int id, AnimationSettings settings)
    {
        for (int i = 0; i < _notes.Count; i++)
        {
            var note = _notes[i];
            if (note.Id != id) continue;
            if (!note.IsHeld) return;

            note.IsHeld = false;
            note.ReleaseLength = Math.Max(1, note.SpanLength);
            note.ReleaseElapsed = 0f;
            note.ReleaseDuration = (float)Math.Max(0.25, (note.Travel - note.ReleaseLength) / Speed(settings));
            RefreshNote(note, settings);
            return;
        }
    }

    private NoteState NewNote(int virtualKey, Rgba color, AnimationSettings settings, double travel, bool sustain = false)
    {
        // Tope defensivo: con pulsaciones muy rápidas o velocidades bajas no se
        // acumulan cientos de elementos; las más antiguas se descartan primero.
        while (_notes.Count >= MaxNotes) _notes.RemoveAt(0);

        double distance = double.IsFinite(travel) && travel > 0
            ? Math.Clamp(travel, 16, 4000)
            : BandHeight(settings);

        return new NoteState
        {
            Id = ++_nextId,
            VirtualKey = virtualKey,
            Color = color,
            Travel = distance,
            IsSustain = sustain,
            Elapsed = 0f
        };
    }

    /// <summary>Avanza todas las notas y retira las que ya terminaron su recorrido.</summary>
    public void Advance(float dt, AnimationSettings settings)
    {
        if (!settings.ShowNotes)
        {
            Clear();
            return;
        }

        if (dt > 0f)
        {
            for (int i = _notes.Count - 1; i >= 0; i--)
            {
                var note = _notes[i];
                note.Elapsed += dt;

                if (note.IsSustain)
                {
                    if (note.IsHeld)
                    {
                        // Mientras se mantiene la tecla nunca caduca: la estela
                        // se queda creciendo hasta llenar la franja y espera.
                        RefreshNote(note, settings);
                        continue;
                    }

                    note.ReleaseElapsed += dt;
                    if (note.ReleaseElapsed >= note.ReleaseDuration)
                    {
                        _notes.RemoveAt(i);
                        continue;
                    }

                    RefreshNote(note, settings);
                    continue;
                }

                if (note.Elapsed >= Lifetime(note, settings))
                {
                    _notes.RemoveAt(i);
                    continue;
                }

                RefreshNote(note, settings);
            }
        }
        else
        {
            // Aunque no haya tiempo que avanzar, un cambio de opacidad en vivo
            // debe reflejarse en las notas que siguen en vuelo.
            Refresh(settings);
        }
    }

    public void Clear()
    {
        if (_notes.Count > 0) _notes.Clear();
        _held.Clear();
    }

    private void Refresh(AnimationSettings settings)
    {
        for (int i = 0; i < _notes.Count; i++) RefreshNote(_notes[i], settings);
    }

    private static void RefreshNote(NoteState note, AnimationSettings settings)
    {
        float maxOpacity = double.IsFinite(settings.NoteOpacity)
            ? Math.Clamp((float)settings.NoteOpacity, 0f, 1f)
            : 0.95f;

        if (note.IsSustain)
        {
            if (note.IsHeld)
            {
                double speed = Speed(settings);
                double span = Math.Min(note.Travel, Math.Max(note.BaseLength, note.Elapsed * speed));
                note.SpanLength = span;
                note.HeadOffset = span;
                note.Progress = note.Travel > 0
                    ? (float)Math.Clamp(span / note.Travel, 0.0, 1.0)
                    : 1f;

                float growIn = Math.Clamp(note.Elapsed / 0.08f, 0f, 1f);
                note.Opacity = maxOpacity * (0.6f + 0.4f * growIn);
                note.Scale = 0.78f + 0.22f * EaseOutBack(Math.Min(1f, note.Elapsed / 0.16f));
            }
            else
            {
                double head = Math.Min(note.Travel, note.ReleaseLength + Speed(settings) * note.ReleaseElapsed);
                note.HeadOffset = head;
                note.SpanLength = note.ReleaseLength;
                note.Progress = note.Travel > 0
                    ? (float)Math.Clamp(head / note.Travel, 0.0, 1.0)
                    : 1f;

                float t = note.ReleaseDuration <= 0f
                    ? 1f
                    : Math.Clamp(note.ReleaseElapsed / note.ReleaseDuration, 0f, 1f);
                note.Opacity = maxOpacity * MathF.Pow(1f - t, 1.25f);
                note.Scale = 1f - 0.18f * t * t;
            }

            return;
        }

        double life = Lifetime(note, settings);
        float progress = life <= 0 ? 1f : Math.Clamp((float)(note.Elapsed / life), 0f, 1f);

        note.Progress = progress;
        note.Opacity = Envelope(progress) * maxOpacity;
        note.Scale = ScaleCurve(progress);
    }

    /// <summary>Fundido: entrada rápida (12 %) y desvanecido suave en la segunda mitad.</summary>
    public static float Envelope(float progress)
    {
        float p = Math.Clamp(progress, 0f, 1f);
        float fadeIn = MathF.Min(1f, p / 0.12f);
        float fadeOut = p <= 0.45f ? 1f : 1f - MathF.Pow((p - 0.45f) / 0.55f, 1.35f);
        return fadeIn * Math.Clamp(fadeOut, 0f, 1f);
    }

    /// <summary>«Pop» al nacer (0,7 → 1 con ligero rebote) y encogido suave al final (hasta 0,65).</summary>
    public static float ScaleCurve(float progress)
    {
        float p = Math.Clamp(progress, 0f, 1f);
        float popIn = 0.7f + 0.3f * EaseOutBack(MathF.Min(1f, p / 0.18f));
        float shrink = p <= 0.45f ? 1f : 1f - 0.35f * MathF.Pow((p - 0.45f) / 0.55f, 2f);
        return popIn * shrink;
    }

    private static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }
}
