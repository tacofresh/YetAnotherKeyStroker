using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KeyOverlay.App.Rendering;
using KeyOverlay.Core.Animation;

namespace KeyOverlay.App;

/// <summary>
/// Selector de color con rueda HSV, brillo y opacidad. Aplica el color en vivo
/// mientras se mueve (el panel y el overlay lo ven al instante) y, si se pulsa
/// «Cancelar», devuelve el color que había al abrirlo.
///
/// El formato que se escribe en el panel sigue siendo <c>#AARRGGBB</c>: este
/// diálogo es una ayuda visual, no cambia cómo se guardan los perfiles.
/// </summary>
public partial class ColorPickerWindow : Window
{
    private readonly Rgba _original;
    private readonly Action<Rgba> _preview;

    /// <summary>Evita que los eventos se disparen mientras se rellena la interfaz.</summary>
    private bool _loading = true;

    /// <summary>Guarda el último color válido para no perderlo si el hexa es inválido.</summary>
    private Rgba _current;

    public ColorPickerWindow(Rgba initial, Action<Rgba> preview)
    {
        _original = initial;
        _current = initial;
        _preview = preview;

        InitializeComponent();

        var hsv = HsvColor.FromRgba(initial);
        Wheel.SetHsv(hsv.H, hsv.S, hsv.V);
        ValueSlider.Value = hsv.V;
        AlphaSlider.Value = initial.A;

        _loading = false;

        Wheel.Changed += Wheel_Changed;
        UpdateVisuals();
    }

    // ------------------------------------------------------------ eventos

    private void Wheel_Changed(object? sender, EventArgs e)
    {
        if (_loading) return;
        Commit();
    }

    private void ValueSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;

        Wheel.Brightness = ValueSlider.Value;
        Commit();
    }

    private void AlphaSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        Commit();
    }

    private void HexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        if (!Rgba.TryParse(HexBox.Text, out var color)) return;

        _current = color;

        var hsv = HsvColor.FromRgba(color);
        _loading = true;
        Wheel.SetHsv(hsv.H, hsv.S, hsv.V);
        ValueSlider.Value = hsv.V;
        AlphaSlider.Value = color.A;
        _loading = false;

        UpdateSwatch(color);
        _preview(color);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Accept_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        // Cualquier cierre que no sea «Aceptar» (Cancelar, Esc o la X) deshace la
        // vista previa: el color solo se conserva si se confirma.
        if (DialogResult != true) _preview(_original);
    }

    // ------------------------------------------------------------ pintado

    private void Commit()
    {
        var color = new HsvColor(Wheel.Hue, Wheel.Saturation, Wheel.Brightness)
            .ToRgba((float)AlphaSlider.Value);
        _current = color;

        _loading = true;
        HexBox.Text = color.ToString();
        _loading = false;

        UpdateSwatch(color);
        _preview(color);
    }

    private void UpdateVisuals()
    {
        _loading = true;
        HexBox.Text = _current.ToString();
        _loading = false;

        UpdateSwatch(_current);
    }

    private void UpdateSwatch(Rgba color) =>
        PreviewSwatch.Background = new SolidColorBrush(ColorInterop.ToColor(color));
}
