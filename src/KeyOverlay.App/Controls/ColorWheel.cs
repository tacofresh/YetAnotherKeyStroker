using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using KeyOverlay.App.Rendering;
using KeyOverlay.Core.Animation;

namespace KeyOverlay.App.Controls;

/// <summary>
/// Rueda de color HSV dibujada a mano: el ángulo es el tono, la distancia al
/// centro la saturación. El brillo (V) se aplica oscureciendo la rueda entera,
/// así lo que ves es siempre el color que va a quedar.
///
/// Sin dependencias: un <see cref="FrameworkElement"/> que se pinta en
/// <see cref="OnRender"/> con un <see cref="DrawingGroup"/> congelado y solo
/// se reconstruye cuando cambia el tamaño o el brillo.
/// </summary>
public sealed class ColorWheel : FrameworkElement
{
    /// <summary>Segmentos de la rueda. 180 se ven suaves a cualquier tamaño razonable.</summary>
    private const int Segments = 180;

    private double _hue;         // 0..360
    private double _saturation;  // 0..1
    private double _brightness = 1;

    private DrawingGroup? _wheel;
    private double _builtSize = -1;
    private double _builtBrightness = -1;

    private Point _center;
    private double _radius;

    /// <summary>Se dispara en cada cambio de tono o saturación (también al arrastrar).</summary>
    public event EventHandler? Changed;

    public double Hue
    {
        get => _hue;
        set
        {
            double v = NormalizeHue(value);
            if (Math.Abs(v - _hue) < 0.0001) return;
            _hue = v;
            InvalidateVisual();
        }
    }

    public double Saturation
    {
        get => _saturation;
        set
        {
            double v = Math.Clamp(value, 0, 1);
            if (Math.Abs(v - _saturation) < 0.0001) return;
            _saturation = v;
            InvalidateVisual();
        }
    }

    /// <summary>Brillo 0..1. Solo afecta al pintado de la rueda, no al marcador.</summary>
    public double Brightness
    {
        get => _brightness;
        set
        {
            double v = Math.Clamp(value, 0, 1);
            if (Math.Abs(v - _brightness) < 0.0001) return;
            _brightness = v;
            InvalidateVisual();
        }
    }

    /// <summary>Fija los tres valores de golpe (sin validar contra los anteriores).</summary>
    public void SetHsv(double hue, double saturation, double brightness)
    {
        _hue = NormalizeHue(hue);
        _saturation = Math.Clamp(saturation, 0, 1);
        _brightness = Math.Clamp(brightness, 0, 1);
        InvalidateVisual();
    }

    private static double NormalizeHue(double hue)
    {
        double h = hue % 360;
        return h < 0 ? h + 360 : h;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 8 || !IsFinite(ActualWidth) || !IsFinite(ActualHeight)) return;

        _center = new Point(ActualWidth / 2, ActualHeight / 2);
        _radius = size / 2 - 3;

        if (_wheel is null || Math.Abs(size - _builtSize) > 0.01
            || Math.Abs(_brightness - _builtBrightness) > 0.001)
        {
            _wheel = BuildWheel(size);
            _builtSize = size;
            _builtBrightness = _brightness;
        }

        dc.DrawDrawing(_wheel);
        DrawMarker(dc);
    }

    private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

    /// <summary>
    /// Construye la rueda: por cada segmento un sector con su tono puro, encima un
    /// degradado radial de blanco (saturación) y, al final, un velo negro que
    /// reproduce el brillo.
    /// </summary>
    private DrawingGroup BuildWheel(double size)
    {
        var group = new DrawingGroup();

        double radius = size / 2 - 3;
        var center = new Point(size / 2, size / 2);
        double step = 360.0 / Segments;
        double ringRadius = radius + 1; // solape mínimo para no dejar costuras

        for (int i = 0; i < Segments; i++)
        {
            double a1 = (i * step - 0.5) * Math.PI / 180.0;
            double a2 = ((i + 1) * step + 0.5) * Math.PI / 180.0;

            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(center, isFilled: true, isClosed: true);
                ctx.LineTo(Polar(center, ringRadius, a1), isStroked: false, isSmoothJoin: false);
                ctx.ArcTo(
                    Polar(center, ringRadius, a2),
                    new Size(ringRadius, ringRadius),
                    0,
                    isLargeArc: false,
                    SweepDirection.Clockwise,
                    isStroked: false,
                    isSmoothJoin: false);
            }

            geometry.Freeze();

            var brush = new SolidColorBrush(ColorInterop.ToColor(new HsvColor(i * step, 1, 1).ToRgba()));
            brush.Freeze();
            group.Children.Add(new GeometryDrawing(brush, null, geometry));
        }

        var saturation = new RadialGradientBrush(
            new GradientStopCollection
            {
                new GradientStop(Colors.White, 0),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 1)
            });
        saturation.Freeze();

        var white = new GeometryDrawing(
            saturation,
            null,
            new EllipseGeometry(center, ringRadius, ringRadius));
        white.Geometry.Freeze();
        group.Children.Add(white);

        byte veil = (byte)Math.Round((1 - _brightness) * 255);
        if (veil > 0)
        {
            group.Children.Add(new GeometryDrawing(
                new SolidColorBrush(Color.FromArgb(veil, 0, 0, 0)),
                null,
                new EllipseGeometry(center, ringRadius, ringRadius)));
        }

        group.Freeze();
        return group;
    }

    private static Point Polar(Point center, double radius, double radians) =>
        new(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));

    private void DrawMarker(DrawingContext dc)
    {
        if (_radius <= 0) return;

        double angle = _hue * Math.PI / 180.0;
        var pos = Polar(_center, _radius * _saturation, angle);

        var halo = new Pen(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), 4);
        var ring = new Pen(Brushes.White, 2);
        halo.Freeze();
        ring.Freeze();

        dc.DrawEllipse(null, halo, pos, 6, 6);
        dc.DrawEllipse(null, ring, pos, 6, 6);
    }

    // ------------------------------------------------------------ entrada

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        CaptureMouse();
        Pick(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured) Pick(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        InvalidateVisual();
    }

    /// <summary>Convierte un punto del control en tono + saturación.</summary>
    private void Pick(Point p)
    {
        if (_radius <= 0) return;

        double dx = p.X - _center.X;
        double dy = p.Y - _center.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);

        double hue = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        if (hue < 0) hue += 360;

        _hue = hue;
        _saturation = Math.Clamp(distance / _radius, 0, 1);

        InvalidateVisual();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
