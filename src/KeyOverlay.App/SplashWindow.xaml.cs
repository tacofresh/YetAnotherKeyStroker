using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace KeyOverlay.App;

/// <summary>
/// Pantalla de arranque sin fondo: el halo, el icono, el título y la barra
/// flotan sobre transparencia real. Cada elemento se anima por separado con
/// <see cref="UIElement.BeginAnimation(DependencyProperty, AnimationTimeline)"/>,
/// que no depende de ningún storyboard con nombres. Un temporizador cierra la
/// ventana siempre, aunque las animaciones no lleguen a completarse.
/// </summary>
public partial class SplashWindow : Window
{
    private static readonly TimeSpan Total = TimeSpan.FromMilliseconds(2450);
    private DispatcherTimer? _timer;
    private bool _closing;

    public event EventHandler? Finished;

    public SplashWindow()
    {
        InitializeComponent();
        Loaded += Splash_Loaded;
    }

    private void Splash_Loaded(object sender, RoutedEventArgs e)
    {
        // El temporizador es la garantía de salida: pase lo que pase con las
        // animaciones, la ventana se cierra y el overlay aparece.
        _timer = new DispatcherTimer { Interval = Total };
        _timer.Tick += (_, _) => Complete();
        _timer.Start();

        StartAnimations();
    }

    private void StartAnimations()
    {
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        var easeInOut = new CubicEase { EasingMode = EasingMode.EaseInOut };

        // ---- Halo: brota y late despacio detrás del icono ----
        var glowOpacity = new DoubleAnimation(0, 0.95, TimeSpan.FromMilliseconds(620))
        {
            EasingFunction = easeOut
        };
        Glow.BeginAnimation(OpacityProperty, glowOpacity);

        var glowScale = new DoubleAnimation(0.72, 1.06, TimeSpan.FromMilliseconds(900))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 }
        };
        GlowScale.BeginAnimation(ScaleTransform.ScaleXProperty, glowScale);
        var glowScaleY = new DoubleAnimation(0.72, 1.06, TimeSpan.FromMilliseconds(900))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 }
        };
        GlowScale.BeginAnimation(ScaleTransform.ScaleYProperty, glowScaleY);

        // Latido continuo del halo (respira mientras dure el splash).
        var pulse = new DoubleAnimation(0.55, 1.0, TimeSpan.FromMilliseconds(760))
        {
            BeginTime = TimeSpan.FromMilliseconds(700),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = easeInOut
        };
        GlowScale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse, HandoffBehavior.Compose);
        GlowScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse, HandoffBehavior.Compose);

        // ---- Icono: entra con rebote, gira un poco y flota ----
        var scaleIn = new DoubleAnimation(0.62, 1.0, TimeSpan.FromMilliseconds(700))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 }
        };
        IconScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleIn);
        IconScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.62, 1.0, TimeSpan.FromMilliseconds(700))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 }
        });

        var rotateIn = new DoubleAnimation(-14, 0, TimeSpan.FromMilliseconds(820))
        {
            EasingFunction = easeOut
        };
        IconRotate.BeginAnimation(RotateTransform.AngleProperty, rotateIn);

        var floatY = new DoubleAnimation(0, -7, TimeSpan.FromMilliseconds(900))
        {
            BeginTime = TimeSpan.FromMilliseconds(560),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = easeInOut
        };
        IconFloat.BeginAnimation(TranslateTransform.YProperty, floatY);

        var iconFade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380));
        IconImage.BeginAnimation(OpacityProperty, iconFade);
        IconShine.BeginAnimation(OpacityProperty, iconFade);

        // ---- Barrido: franja de luz sobre la imagen completa del icono ----
        IconShine.Fill = BuildSweepBrush();
        var shineX = new DoubleAnimation(-1.25, 1.25, TimeSpan.FromMilliseconds(1150))
        {
            BeginTime = TimeSpan.FromMilliseconds(420),
            EasingFunction = easeInOut
        };
        if (IconShine.Fill is LinearGradientBrush iconSweep &&
            iconSweep.RelativeTransform is TranslateTransform iconSweepShift)
        {
            iconSweepShift.BeginAnimation(TranslateTransform.XProperty, shineX);
        }

        // ---- Título: aparece y un barrido cian→blanco→magenta lo recorre ----
        TitleBase.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(600))
            {
                BeginTime = TimeSpan.FromMilliseconds(320),
                EasingFunction = easeOut
            });

        TitleSweep.Foreground = BuildSweepBrush();
        if (TitleSweep.Foreground is LinearGradientBrush titleSweep &&
            titleSweep.RelativeTransform is TranslateTransform titleSweepShift)
        {
            titleSweepShift.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(-1.25, 1.25, TimeSpan.FromMilliseconds(1250))
                {
                    BeginTime = TimeSpan.FromMilliseconds(480),
                    EasingFunction = easeInOut
                });
        }

        // ---- Subtítulo: sube y aparece ----
        Subtitle.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(520))
            {
                BeginTime = TimeSpan.FromMilliseconds(760),
                EasingFunction = easeOut
            });
        SubtitleShift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(620))
            {
                BeginTime = TimeSpan.FromMilliseconds(760),
                EasingFunction = easeOut
            });

        // ---- Barra: se llena y termina justo antes del cierre ----
        BarTrack.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(500))
            {
                BeginTime = TimeSpan.FromMilliseconds(620),
                EasingFunction = easeOut
            });

        double target = BarTrack.ActualWidth > 0 ? BarTrack.ActualWidth : 300;
        var bar = new DoubleAnimation(0, target, TimeSpan.FromMilliseconds(1500))
        {
            BeginTime = TimeSpan.FromMilliseconds(700),
            EasingFunction = easeOut
        };
        Progress.BeginAnimation(FrameworkElement.WidthProperty, bar);

        // ---- Salida: todo se desvanece antes de dar paso al overlay ----
        var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(360))
        {
            BeginTime = TimeSpan.FromMilliseconds(2000),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        Root.BeginAnimation(OpacityProperty, fadeOut);
    }

    /// <summary>
    /// Pincel de barrido: una franja estrecha y luminosa sobre fondo
    /// transparente, desplazada fuera de la forma al principio. Al animar el
    /// <see cref="TranslateTransform"/> de su transformación relativa, la franja
    /// cruza la forma de izquierda a derecha.
    /// </summary>
    private static LinearGradientBrush BuildSweepBrush()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0),
            ColorInterpolationMode = ColorInterpolationMode.SRgbLinearInterpolation,
            RelativeTransform = new TranslateTransform(-1.25, 0)
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.00));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.36));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x8C, 0x53, 0xD8, 0xFF), 0.44));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF), 0.50));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x8C, 0xFF, 0x4F, 0xD8), 0.56));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.64));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1.00));
        return brush;
    }

    private void Splash_Click(object sender, MouseButtonEventArgs e) => Complete();

    private void Splash_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || e.Key == Key.Enter || e.Key == Key.Space)
            Complete();
    }

    private void Complete()
    {
        if (_closing) return;
        _closing = true;
        _timer?.Stop();
        _timer = null;
        Finished?.Invoke(this, EventArgs.Empty);
        Close();
    }
}
