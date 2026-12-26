using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using KeyOverlay.App.Rendering;
using KeyOverlay.Core.Animation;
using KeyOverlay.Core.Models;

namespace KeyOverlay.App.Rendering;

/// <summary>
/// Elemento visual de una tecla. Se crea una sola vez por perfil y luego solo
/// se actualizan propiedades ya existentes (brushes, transforms, tamaños). Nada
/// de crear/eliminar elementos por frame: eso es lo que provoca GC y tirones.
/// </summary>
internal sealed class KeyVisual : Grid
{
    private readonly Grid _shineHolder;
    private readonly Border _body;
    private readonly Rectangle _shine;
    private readonly Border _ripple;
    private readonly Border _ring;
    private readonly Grid _fillHolder;
    private readonly Border _fill;
    private readonly Grid _sweepHolder;
    private readonly Rectangle _sweep;
    private readonly TranslateTransform _sweepShift;
    private readonly LinearGradientBrush _sweepBrush;
    private readonly TextBlock _label;
    private readonly TextBlock _counter;
    private readonly TextBlock _kps;
    private readonly ScaleTransform _scale;
    private readonly TranslateTransform _translate;
    private readonly DropShadowEffect _glow;

    private SolidColorBrush _fillBrush = new(Colors.Transparent);
    private SolidColorBrush _borderBrush = new(Colors.Transparent);
    private SolidColorBrush _laneBrush = new(Colors.Transparent);
    private SolidColorBrush _fillLevelBrush = new(Colors.Transparent);
    private SolidColorBrush _labelBrush = new(Colors.White);
    private SolidColorBrush _footBrush = new(Colors.White);
    private long _lastPresses = -1;
    private double _lastKps;

    private double _layoutScale = 1;
    private double _layoutPadding;

    public KeyVisual(KeyBinding binding, AnimationSettings settings, double layoutScale, double layoutPadding)
    {
        Binding = binding;

        SnapsToDevicePixels = false;
        UseLayoutRounding = false;
        ClipToBounds = false;

        _scale = new ScaleTransform(1, 1);
        _translate = new TranslateTransform(0, 0);
        RenderTransform = new TransformGroup { Children = { _scale, _translate } };
        RenderTransformOrigin = new Point(0.5, 0.5);

        // Ripple va por fuera del cuerpo, detrás del relleno.
        _ripple = new Border
        {
            CornerRadius = new CornerRadius(binding.CornerRadius),
            BorderThickness = new Thickness(2),
            Opacity = 0,
            IsHitTestVisible = false
        };

        // Anillo del modo neon: mismo contorno, más fino y también por fuera.
        _ring = new Border
        {
            CornerRadius = new CornerRadius(binding.CornerRadius),
            BorderThickness = new Thickness(3),
            Opacity = 0,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };

        _shine = new Rectangle
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Opacity = 0,
            IsHitTestVisible = false,
            RadiusX = 2,
            RadiusY = 2
        };
        _shineHolder = new Grid { ClipToBounds = true, IsHitTestVisible = false };
        _shineHolder.Children.Add(_shine);

        _body = new Border
        {
            CornerRadius = new CornerRadius(binding.CornerRadius),
            BorderThickness = new Thickness(1.5),
            IsHitTestVisible = false
        };

        // Relleno ascendente: capa recortada al cuerpo que crece desde abajo.
        _fill = new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            CornerRadius = new CornerRadius(0),
            Opacity = 0.9,
            IsHitTestVisible = false
        };
        _fillHolder = new Grid { ClipToBounds = true, IsHitTestVisible = false, Opacity = 0 };
        _fillHolder.Children.Add(_fill);

        // Barrido de luz: banda diagonal recortada al cuerpo.
        _sweepBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1)
        };
        _sweepBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.0));
        _sweepBrush.GradientStops.Add(new GradientStop(Color.FromArgb(230, 255, 255, 255), 0.5));
        _sweepBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));

        _sweepShift = new TranslateTransform(-400, 0);
        _sweep = new Rectangle
        {
            Fill = _sweepBrush,
            Opacity = 0,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            RenderTransform = _sweepShift
        };
        _sweepHolder = new Grid { ClipToBounds = true, IsHitTestVisible = false, Opacity = 0 };
        _sweepHolder.Children.Add(_sweep);

        _glow = new DropShadowEffect
        {
            BlurRadius = 0,
            ShadowDepth = 0,
            Opacity = 0,
            Color = Colors.White
        };
        _body.Effect = _glow;

        var textPanel = new Grid { IsHitTestVisible = false };
        textPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        textPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _label = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Foreground = _labelBrush
        };

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 4)
        };

        _counter = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = _footBrush
        };

        _kps = new TextBlock
        {
            FontSize = 11,
            Margin = new Thickness(6, 0, 0, 0),
            Foreground = _footBrush
        };

        footer.Children.Add(_counter);
        footer.Children.Add(_kps);
        Grid.SetRow(_label, 0);
        Grid.SetRow(footer, 1);
        textPanel.Children.Add(_label);
        textPanel.Children.Add(footer);

        Children.Add(_ripple);
        Children.Add(_ring);
        Children.Add(_body);
        Children.Add(_fillHolder);
        Children.Add(_shineHolder);
        Children.Add(_sweepHolder);
        Children.Add(textPanel);

        ApplyGeometry(binding, layoutScale, layoutPadding);
        ApplyStaticStyle(settings);
    }

    public KeyBinding Binding { get; private set; }

    /// <summary>
    /// Reaplica posición/tamaño. <paramref name="layoutScale"/> y
    /// <paramref name="layoutPadding"/> vienen del perfil y NO se escriben en el
    /// binding: así, subir y bajar la escala nunca degrada las posiciones originales.
    /// </summary>
    public void ApplyGeometry(KeyBinding binding, double layoutScale, double layoutPadding)
    {
        Binding = binding;
        _layoutScale = layoutScale <= 0 ? 1 : layoutScale;
        _layoutPadding = Math.Max(0, layoutPadding);

        Width = Math.Max(4, binding.Width * _layoutScale);
        Height = Math.Max(4, binding.Height * _layoutScale);
        Margin = new Thickness(
            (binding.X + _layoutPadding) * _layoutScale,
            (binding.Y + _layoutPadding) * _layoutScale,
            0, 0);

        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;

        var radius = new CornerRadius(binding.CornerRadius * _layoutScale);
        _body.CornerRadius = radius;
        _ripple.CornerRadius = radius;
        _ring.CornerRadius = radius;

        // Ripple y anillo nacen desde el borde del cuerpo y se expanden hacia fuera.
        _ripple.Margin = new Thickness(0);
        _ring.Margin = new Thickness(0);
    }

    public void ApplyStaticStyle(AnimationSettings settings)
    {
        _label.Text = Binding.DisplayLabel;
        _label.Visibility = settings.ShowLabels ? Visibility.Visible : Visibility.Collapsed;
        _label.FontSize = Math.Max(6, settings.LabelFontSize * _layoutScale);
        _label.FontFamily = FontChoice.Resolve(settings.LabelFontFamily, _label.FontFamily);
        _label.FontWeight = settings.LabelFontBold ? FontWeights.Bold : FontWeights.SemiBold;
        _label.FontStyle = settings.LabelFontItalic ? FontStyles.Italic : FontStyles.Normal;

        _labelBrush.Color = ColorInterop.ToColor(
            Rgba.Parse(settings.LabelColor, new Rgba(1f, 1f, 1f, 0.87f)));
        _footBrush.Color = ColorInterop.ToColor(
            Rgba.Parse(settings.FooterColor, new Rgba(1f, 1f, 1f, 0.86f)));

        _counter.Visibility = settings.ShowCounters ? Visibility.Visible : Visibility.Collapsed;
        _kps.Visibility = settings.ShowKps ? Visibility.Visible : Visibility.Collapsed;
        _counter.FontSize = Math.Max(5, settings.FooterFontSize * _layoutScale);
        _kps.FontSize = Math.Max(5, settings.FooterFontSize * _layoutScale);
        _counter.FontFamily = FontChoice.Resolve(settings.FooterFontFamily, _counter.FontFamily);
        _kps.FontFamily = _counter.FontFamily;
        _kps.Margin = new Thickness(6 * _layoutScale, 0, 0, 0);

        var baseColor = Rgba.Parse(Binding.Color, new Rgba(0.33f, 0.85f, 1f, 1f));
        _glow.Color = ColorInterop.ToColor(baseColor);

        // El radio global del perfil manda sobre el de cada tecla; 0 significa
        // "usa el valor de la tecla" para no perder los presets redondeados.
        if (settings.KeyCornerRadius >= 0)
        {
            var radius = new CornerRadius(settings.KeyCornerRadius * _layoutScale);
            _body.CornerRadius = radius;
            _ripple.CornerRadius = radius;
            _ring.CornerRadius = radius;
        }
    }

    public void Update(
        in KeyVisualState state,
        AnimationSettings settings,
        long presses,
        double kps,
        bool editing)
    {
        _fillBrush.Color = ColorInterop.ToColor(
            state.FillColor.WithAlpha((float)settings.BackgroundOpacity));
        _borderBrush.Color = ColorInterop.ToColor(state.BorderColor);
        _laneBrush.Color = ColorInterop.ToColor(state.BorderColor);

        if (!ReferenceEquals(_body.Background, _fillBrush)) _body.Background = _fillBrush;
        if (!ReferenceEquals(_body.BorderBrush, _borderBrush)) _body.BorderBrush = _borderBrush;

        _body.BorderThickness = new Thickness(state.BorderThickness);

        _scale.ScaleX = state.Scale;
        _scale.ScaleY = state.Scale;

        _glow.Opacity = Math.Clamp(state.GlowIntensity, 0, 1);
        _glow.BlurRadius = 8 + 26 * Math.Clamp(state.GlowIntensity, 0, 1);

        // Lane
        if (state.LaneHeight > 0.5f)
        {
            double laneWidth = Math.Max(6, Width * 0.34);
            _shine.Width = laneWidth;
            _shine.Height = state.LaneHeight * _layoutScale;
            _shine.Margin = new Thickness(0, 0, 0, -state.LaneOffsetY * _layoutScale);
            _shine.Fill = _laneBrush;
            _shine.Opacity = state.LaneOpacity * 0.95;
            _shine.Visibility = Visibility.Visible;
            _shineHolder.Visibility = Visibility.Visible;
        }
        else
        {
            _shine.Visibility = Visibility.Collapsed;
        }

        // Ripple
        if (state.RippleProgress >= 0f)
        {
            _ripple.Visibility = Visibility.Visible;
            _ripple.Opacity = state.RippleOpacity;
            _ripple.BorderBrush = _borderBrush;
            _ripple.RenderTransformOrigin = new Point(0.5, 0.5);
            _ripple.RenderTransform = new ScaleTransform(state.RippleScale, state.RippleScale);
        }
        else if (_ripple.Visibility != Visibility.Collapsed)
        {
            _ripple.Visibility = Visibility.Collapsed;
        }

        // Neon ring
        if (state.RingProgress >= 0f)
        {
            _ring.Visibility = Visibility.Visible;
            _ring.Opacity = state.RingOpacity;
            _ring.BorderBrush = _borderBrush;
            _ring.BorderThickness = new Thickness(Math.Max(1, state.RingThickness));
            _ring.RenderTransformOrigin = new Point(0.5, 0.5);
            _ring.RenderTransform = new ScaleTransform(state.RingScale, state.RingScale);
        }
        else if (_ring.Visibility != Visibility.Collapsed)
        {
            _ring.Visibility = Visibility.Collapsed;
        }

        // Relleno ascendente
        if (state.FillLevel > 0.01f)
        {
            double level = Math.Clamp(state.FillLevel, 0f, 1f);
            _fillLevelBrush.Color = ColorInterop.ToColor(
                state.FillColor.WithAlpha((float)settings.BackgroundOpacity * 1.6f));
            _fill.Background = _fillLevelBrush;
            _fill.Height = Math.Max(1, Height * level);
            _fillHolder.Visibility = Visibility.Visible;
            _fillHolder.Opacity = 1;
        }
        else if (_fillHolder.Visibility != Visibility.Collapsed)
        {
            _fillHolder.Visibility = Visibility.Collapsed;
        }

        // Barrido de luz
        if (state.SweepProgress >= 0f)
        {
            double bandWidth = Math.Max(8, Width * (float)settings.SweepWidth);
            double travel = Width + bandWidth;

            _sweep.Width = bandWidth;
            _sweep.Height = Math.Max(Height, Width) * 1.6;
            _sweepShift.X = -bandWidth + travel * state.SweepProgress;
            _sweepShift.Y = (Height - _sweep.Height) / 2;
            _sweepHolder.Opacity = state.SweepOpacity;
            _sweepHolder.Visibility = Visibility.Visible;
        }
        else if (_sweepHolder.Visibility != Visibility.Collapsed)
        {
            _sweepHolder.Visibility = Visibility.Collapsed;
        }

        // Texto
        if (settings.ShowCounters || settings.ShowKps)
        {
            // El KPS solo se recalcula cada N frames (NaN en los intermedios). Si se
            // escribiera siempre, el texto alternaría entre el valor real y "NaN".
            // Con NaN se deja el último texto escrito y no se toca nada.
            if (presses != _lastPresses)
            {
                _lastPresses = presses;
                _counter.Text = presses.ToString();
            }

            if (settings.ShowKps && !double.IsNaN(kps))
            {
                _lastKps = kps;
                _kps.Text = kps.ToString("0.0");
            }
        }

        _translate.X = state.ShakeX * _layoutScale;
        _translate.Y = state.ShakeY * _layoutScale;

        if (editing)
        {
            _body.BorderThickness = new Thickness(1);
            _borderBrush.Color = Color.FromArgb(140, 255, 255, 255);
        }
    }
}
