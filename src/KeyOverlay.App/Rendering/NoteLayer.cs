using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using KeyOverlay.Core.Animation;
using KeyOverlay.Core.Models;

namespace KeyOverlay.App.Rendering;

/// <summary>
/// Dibuja las notas que salen al pulsar cada tecla sobre un Canvas que cubre
/// toda la ventana del overlay. La simulación vive en <see cref="NoteField"/>
/// (core); aquí solo se reciclan los elementos WPF y se colocan según su
/// progreso, con un estilo distinto por nota y un brillo del color de la tecla.
/// </summary>
public sealed class NoteLayer
{
    private readonly Canvas _canvas;
    private readonly NoteField _field = new();
    private readonly Dictionary<int, LiveNote> _live = new();
    private readonly Dictionary<int, Point> _anchors = new();
    private readonly Dictionary<int, HeldStream> _streams = new();
    private readonly Dictionary<NoteStyle, Stack<NoteView>> _pool = new();
    private readonly HashSet<int> _alive = new();
    private NoteScrollDirection _direction = NoteScrollDirection.Up;

    private sealed class HeldStream
    {
        public required int VirtualKey { get; init; }
        public required Rgba Color { get; init; }
        public required Point Anchor { get; init; }
        public double Timer { get; set; }
    }

    private sealed class LiveNote
    {
        public required NoteView View { get; init; }
        public required NoteStyle Style { get; init; }
        public required Point Anchor { get; init; }
        public required Rgba Color { get; init; }
    }

    public NoteLayer(Canvas canvas) => _canvas = canvas;

    /// <summary>Notas en vuelo (para pruebas o depuración).</summary>
    public int ActiveCount => _field.Notes.Count;

    /// <summary>Retira todas las notas y devuelve sus elementos al reciclado.</summary>
    public void Clear()
    {
        _streams.Clear();
        _field.Clear();
        _anchors.Clear();
        foreach (var live in _live.Values) Release(live.View);
        _live.Clear();
    }

    /// <summary>
    /// Registra la pulsación de una tecla: en Píldora y Cometa lanza una nota
    /// larga que estira su estela; en el resto lanza una nota normal y deja
    /// activo el chorro continuo mientras la tecla siga mantenida.
    /// </summary>
    public void Press(int virtualKey, Rgba color, Point anchor, AnimationSettings settings)
    {
        if (!settings.ShowNotes) return;

        SyncDirection(settings);

        if (NoteField.UsesSustain(settings.NoteStyle))
        {
            _streams.Remove(virtualKey);
            var note = _field.SpawnSustain(virtualKey, color, settings, TravelFor(anchor, settings));
            _anchors[note.Id] = anchor;
            return;
        }

        // Estilos sin estela aprovechable (anillo, rombo, nota musical): nota
        // inmediata y, si la tecla sigue pulsada, chorro continuo hasta soltarla.
        SpawnStreamNote(virtualKey, color, anchor, settings);
        _streams[virtualKey] = new HeldStream
        {
            VirtualKey = virtualKey,
            Color = color,
            Anchor = anchor,
            Timer = NoteField.StreamInterval
        };
    }

    /// <summary>Al soltar la tecla: corta el chorro o suelta la nota larga.</summary>
    public void Release(int virtualKey, AnimationSettings settings)
    {
        _streams.Remove(virtualKey);
        _field.ReleaseHeld(virtualKey, settings);
    }

    private void SyncDirection(AnimationSettings settings)
    {
        if (settings.NoteDirection == _direction) return;

        // Las notas en vuelo usan el anclaje y la dirección anteriores.
        Clear();
        _direction = settings.NoteDirection;
    }

    private void SpawnStreamNote(int virtualKey, Rgba color, Point anchor, AnimationSettings settings)
    {
        var note = _field.Spawn(virtualKey, color, settings, TravelFor(anchor, settings));
        _anchors[note.Id] = anchor;
    }

    /// <summary>
    /// Distancia que puede recorrer una nota desde su anclaje sin salir recortada
    /// por la ventana: la franja completa o lo que haya hasta el borde visible.
    /// </summary>
    private double TravelFor(Point anchor, AnimationSettings settings)
    {
        double band = NoteField.BandHeight(settings);
        double size = double.IsFinite(settings.NoteSize) ? Math.Clamp(settings.NoteSize, 6, 40) : 14;

        // Se descuenta el saliente de la nota (la cabeza del cometa es la más larga)
        // y los 8 px de margen del Root entre el Canvas y el borde de la ventana.
        double edge = _direction == NoteScrollDirection.Up
            ? anchor.Y + 8
            : _canvas.ActualHeight - anchor.Y + 8;

        if (edge <= 1) return band;
        return Math.Clamp(Math.Min(band, edge - size * 1.4), 16, band);
    }

    /// <summary>Avanza la simulación y sincroniza los elementos WPF con las notas vivas.</summary>
    public void Update(float dt, AnimationSettings settings)
    {
        SyncDirection(settings);

        if (!settings.ShowNotes) _streams.Clear();

        _field.Advance(dt, settings);

        // Chorro continuo de las teclas mantenidas en estilos sin estela. Al
        // cambiar en vivo a un estilo con estela se corta el chorro.
        if (_streams.Count > 0)
        {
            if (!settings.ShowNotes || NoteField.UsesSustain(settings.NoteStyle))
            {
                _streams.Clear();
            }
            else if (dt > 0f)
            {
                foreach (var stream in _streams.Values)
                {
                    stream.Timer -= dt;
                    int guard = 0;
                    while (stream.Timer <= 0 && guard++ < 16)
                    {
                        SpawnStreamNote(stream.VirtualKey, stream.Color, stream.Anchor, settings);
                        stream.Timer += NoteField.StreamInterval;
                    }

                    if (stream.Timer <= 0) stream.Timer = NoteField.StreamInterval;
                }
            }
        }

        _alive.Clear();
        foreach (var note in _field.Notes) _alive.Add(note.Id);

        // Suelta los visuales y anclajes de las notas que ya terminaron.
        if (_live.Count > 0)
        {
            List<int>? dead = null;
            foreach (int id in _live.Keys)
                if (!_alive.Contains(id)) (dead ??= new List<int>()).Add(id);

            if (dead is not null)
            {
                foreach (int id in dead)
                {
                    Release(_live[id].View);
                    _live.Remove(id);
                }
            }
        }

        if (_anchors.Count > 0)
        {
            List<int>? stale = null;
            foreach (int id in _anchors.Keys)
                if (!_alive.Contains(id)) (stale ??= new List<int>()).Add(id);

            if (stale is not null)
                foreach (int id in stale) _anchors.Remove(id);
        }

        double band = NoteField.BandHeight(settings);
        double size = double.IsFinite(settings.NoteSize) ? Math.Clamp(settings.NoteSize, 6, 40) : 14;
        double sign = _direction == NoteScrollDirection.Up ? -1 : 1;

        foreach (var note in _field.Notes)
        {
            if (!_anchors.TryGetValue(note.Id, out var anchor)) continue;

            var color = note.Color.WithAlpha(1f);
            if (!_live.TryGetValue(note.Id, out var live)
                || live.Style != settings.NoteStyle
                || live.Color != color)
            {
                if (live is not null)
                {
                    Release(live.View);
                    _live.Remove(note.Id);
                }

                live = new LiveNote
                {
                    View = Acquire(settings.NoteStyle, color),
                    Style = settings.NoteStyle,
                    Anchor = anchor,
                    Color = color
                };
                _live[note.Id] = live;
            }

            live.View.Apply(note, size, band, live.Anchor, sign);
        }
    }

    private NoteView Acquire(NoteStyle style, Rgba color)
    {
        if (!_pool.TryGetValue(style, out var stack))
        {
            stack = new Stack<NoteView>();
            _pool[style] = stack;
        }

        NoteView view;
        if (stack.Count > 0)
        {
            view = stack.Pop();
            view.SetColor(ColorInterop.ToColor(color));
        }
        else
        {
            view = new NoteView(style, ColorInterop.ToColor(color));
        }

        if (view.Root.Parent is null) _canvas.Children.Add(view.Root);
        return view;
    }

    private void Release(NoteView view)
    {
        _canvas.Children.Remove(view.Root);
        view.Root.Opacity = 0;

        if (!_pool.TryGetValue(view.Style, out var stack))
        {
            stack = new Stack<NoteView>();
            _pool[view.Style] = stack;
        }

        if (stack.Count < 96) stack.Push(view);
    }
}

/// <summary>
/// Elemento visual de una nota. Cada estilo construye su forma una sola vez y
/// <see cref="Apply"/> solo actualiza tamaño, posición, transformaciones y opacidad.
/// </summary>
internal sealed class NoteView
{
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly RotateTransform _rotate = new();
    private readonly TranslateTransform _shift = new();

    private readonly SolidColorBrush _solid;
    private readonly SolidColorBrush _soft;
    private readonly DropShadowEffect _glow;

    private Border? _pill;
    private Rectangle? _tail;
    private Ellipse? _head;
    private GradientStop? _tailStart;
    private GradientStop? _tailMid;
    private GradientStop? _tailEnd;
    private GradientStop? _pillTop;
    private GradientStop? _pillBottom;
    private GradientStop? _diamondCenter;
    private GradientStop? _diamondEdge;
    private Ellipse? _ring;
    private TextBlock? _glyph;

    public FrameworkElement Root { get; }
    public NoteStyle Style { get; }

    public NoteView(NoteStyle style, Color color)
    {
        Style = style;
        _solid = new SolidColorBrush(color);
        _soft = new SolidColorBrush(Color.FromArgb(0x24, color.R, color.G, color.B));
        _glow = new DropShadowEffect
        {
            ShadowDepth = 0,
            BlurRadius = 12,
            Opacity = 0.85,
            Color = color
        };

        var group = new TransformGroup();
        group.Children.Add(_scale);
        group.Children.Add(_rotate);
        group.Children.Add(_shift);

        FrameworkElement root;

        switch (style)
        {
            case NoteStyle.Comet:
            {
                var grid = new Grid { RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = group };

                var tailBrush = new LinearGradientBrush
                {
                    StartPoint = new Point(0.5, 0),
                    EndPoint = new Point(0.5, 1)
                };
                _tailStart = new GradientStop(color, 0.0);
                _tailMid = new GradientStop(color, 0.22);
                _tailEnd = new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1.0);
                tailBrush.GradientStops.Add(_tailStart);
                tailBrush.GradientStops.Add(_tailMid);
                tailBrush.GradientStops.Add(_tailEnd);

                _tail = new Rectangle
                {
                    Fill = tailBrush,
                    HorizontalAlignment = HorizontalAlignment.Center
                };

                _head = new Ellipse
                {
                    Fill = _solid,
                    VerticalAlignment = VerticalAlignment.Top,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Effect = _glow
                };

                grid.Children.Add(_tail);
                grid.Children.Add(_head);
                root = grid;
                break;
            }

            case NoteStyle.Diamond:
            {
                var fill = new RadialGradientBrush
                {
                    GradientOrigin = new Point(0.5, 0.5),
                    Center = new Point(0.5, 0.5),
                    RadiusX = 0.65,
                    RadiusY = 0.65
                };
                _diamondCenter = new GradientStop(Lighten(color, 0.55), 0.0);
                _diamondEdge = new GradientStop(color, 1.0);
                fill.GradientStops.Add(_diamondCenter);
                fill.GradientStops.Add(_diamondEdge);

                root = new Path
                {
                    Data = Geometry.Parse("M 0.5,0 L 1,0.5 L 0.5,1 L 0,0.5 Z"),
                    Stretch = Stretch.Fill,
                    Fill = fill,
                    Effect = _glow,
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = group
                };
                break;
            }

            case NoteStyle.Ring:
            {
                _ring = new Ellipse
                {
                    Stroke = _solid,
                    Fill = _soft,
                    Effect = _glow,
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = group
                };
                root = _ring;
                break;
            }

            case NoteStyle.MusicNote:
            {
                var grid = new Grid { RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = group };
                _glyph = new TextBlock
                {
                    Text = "♪",
                    FontFamily = new FontFamily("Segoe UI Symbol"),
                    FontWeight = FontWeights.Bold,
                    Foreground = _solid,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Effect = _glow
                };
                grid.Children.Add(_glyph);
                root = grid;
                break;
            }

            default: // Pill
            {
                var fill = new LinearGradientBrush
                {
                    StartPoint = new Point(0.5, 0),
                    EndPoint = new Point(0.5, 1)
                };
                _pillTop = new GradientStop(Lighten(color, 0.45), 0.0);
                _pillBottom = new GradientStop(color, 1.0);
                fill.GradientStops.Add(_pillTop);
                fill.GradientStops.Add(_pillBottom);

                _pill = new Border
                {
                    Background = fill,
                    Effect = _glow,
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = group
                };
                root = _pill;
                break;
            }
        }

        Root = root;
        Root.IsHitTestVisible = false;
    }

    /// <summary>Cambia el color de la nota al recuperarla del reciclado.</summary>
    public void SetColor(Color color)
    {
        _solid.Color = color;
        _soft.Color = Color.FromArgb(0x24, color.R, color.G, color.B);
        _glow.Color = color;

        if (_tailStart is not null) _tailStart.Color = color;
        if (_tailMid is not null) _tailMid.Color = color;
        if (_tailEnd is not null) _tailEnd.Color = Color.FromArgb(0, color.R, color.G, color.B);
        if (_pillTop is not null) _pillTop.Color = Lighten(color, 0.45);
        if (_pillBottom is not null) _pillBottom.Color = color;
        if (_diamondCenter is not null) _diamondCenter.Color = Lighten(color, 0.55);
        if (_diamondEdge is not null) _diamondEdge.Color = color;
    }

    /// <summary>Coloca la nota según su progreso y aplica la animación propia del estilo.</summary>
    public void Apply(NoteState note, double size, double band, Point anchor, double sign)
    {
        // Nota larga (tecla mantenida) en estilos con estela: se dibuja desde el
        // ancla hasta el borde delantero con la longitud que haya alcanzado.
        bool stretched = note.IsSustain
            && note.SpanLength > 0
            && (Style == NoteStyle.Pill || Style == NoteStyle.Comet);

        double w, h;
        if (stretched)
        {
            w = Style == NoteStyle.Comet ? size : size * 1.7;
            h = Math.Max(1, note.SpanLength);
        }
        else
        {
            switch (Style)
            {
                case NoteStyle.Comet: w = size; h = size * 3.4; break;
                case NoteStyle.Diamond: w = size * 1.25; h = size * 1.25; break;
                case NoteStyle.Ring: w = size * 1.5; h = size * 1.5; break;
                case NoteStyle.MusicNote: w = size * 1.9; h = size * 1.9; break;
                default: w = size * 1.7; h = size * 0.78; break; // Pill
            }
        }

        Root.Width = w;
        Root.Height = h;
        Canvas.SetLeft(Root, anchor.X - w / 2);

        if (stretched)
        {
            double top = sign < 0
                ? anchor.Y - note.HeadOffset
                : anchor.Y + Math.Max(0, note.HeadOffset - note.SpanLength);
            Canvas.SetTop(Root, top);
        }
        else
        {
            Canvas.SetTop(Root, anchor.Y + sign * note.Progress * band - h / 2);
        }

        Root.Opacity = note.Opacity;

        _glow.BlurRadius = Math.Max(6, size * 0.9);

        double s = note.Scale, sy = s, rot = 0, shiftX = 0;
        switch (Style)
        {
            case NoteStyle.Pill:
                if (_pill is not null) _pill.CornerRadius = new CornerRadius(Math.Min(h, w) / 2);
                break;

            case NoteStyle.Comet:
                // Hacia abajo se voltea para que la cabeza brillante siga yendo delante.
                if (sign > 0) sy = -s;
                if (_tail is not null) _tail.Width = Math.Max(2, size * 0.62);
                if (_head is not null)
                {
                    _head.Width = size;
                    _head.Height = size;
                }
                break;

            case NoteStyle.Diamond:
                rot = note.Progress * 150.0;
                shiftX = Math.Sin(note.Progress * Math.PI * 2) * size * 0.22;
                break;

            case NoteStyle.Ring:
                s *= 0.8 + 0.55 * note.Progress;
                if (_ring is not null) _ring.StrokeThickness = Math.Max(1.4, size * 0.16);
                break;

            case NoteStyle.MusicNote:
                rot = Math.Sin(note.Progress * Math.PI * 2) * 16.0;
                shiftX = Math.Sin(note.Progress * Math.PI * 3) * size * 0.28;
                if (_glyph is not null) _glyph.FontSize = Math.Max(8, size * 1.65);
                break;
        }

        _scale.ScaleX = s;
        _scale.ScaleY = sy;
        _rotate.Angle = rot;
        _shift.X = shiftX;
    }

    private static Color Lighten(Color c, double amount) => Color.FromArgb(
        c.A,
        (byte)Math.Clamp(c.R + (255 - c.R) * amount, 0, 255),
        (byte)Math.Clamp(c.G + (255 - c.G) * amount, 0, 255),
        (byte)Math.Clamp(c.B + (255 - c.B) * amount, 0, 255));
}
