using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KeyOverlay.App.Localization;
using KeyOverlay.Core.Animation;
using KeyOverlay.Core.Models;
using KeyOverlay.Core.Storage;

namespace KeyOverlay.App;

/// <summary>
/// Panel de configuración en tres pestañas (Visual, Tamaño, Teclas). Trabaja sobre
/// una COPIA del perfil del overlay; los cambios se aplican en vivo al overlay y
/// solo se escriben a disco al pulsar «Guardar».
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly OverlayWindow _overlay;
    private readonly ProfileStore _store = new();

    private OverlayProfile _working = new();
    private KeyBinding? _selectedKey;
    private readonly List<KeyEntry> _entries = new();

    /// <summary>
    /// True mientras el botón de captura está escuchando. El overlay entrega la
    /// primera tecla física al panel en lugar de contarla mientras dura.
    /// </summary>
    private bool _capturingKey;

    /// <summary>El overlay llama aquí con la primera tecla física pulsada.</summary>
    private void OnCapturedKey(int virtualKey)
    {
        if (!_capturingKey) return;
        EndKeyCapture();
        AddKey(virtualKey);
    }

    private void BeginKeyCapture()
    {
        if (!CanApply) return;

        _capturingKey = true;
        _overlay.KeyCaptureSink = OnCapturedKey;
        AddKeyCaptureButton.Content = Loc.T("Btn_AddKeyCaptureWaiting");
    }

    private void EndKeyCapture()
    {
        if (!_capturingKey) return;

        _capturingKey = false;
        _overlay.KeyCaptureSink = null;
        AddKeyCaptureButton.Content = Loc.T("Btn_AddKeyCapture");
    }

    /// <summary>
    /// Arranca en true a propósito. Mientras corre <see cref="Window.InitializeComponent"/>
    /// WPF crea los sliders en orden; al fijar el <c>Minimum</c> de uno temprano se
    /// fuerza un cambio de <c>Value</c> y salta su <c>ValueChanged</c> cuando los
    /// sliders declarados más abajo todavía son nulos. Suprimir hasta el final del
    /// constructor evita ese NullReferenceException al abrir el panel.
    /// </summary>
    private bool _suppressEvents = true;

    /// <summary>False hasta que el constructor ha terminado de enlazar todo.</summary>
    private bool _ready;

    public SettingsWindow(OverlayWindow overlay, SettingsTab tab = SettingsTab.Visual)
    {
        // Se asigna ANTES de InitializeComponent: los manejadores del XAML pueden
        // dispararse durante la carga y necesitan un overlay válido.
        _overlay = overlay;

        InitializeComponent();

        foreach (var mode in Enum.GetValues<AnimationMode>())
            ModeCombo.Items.Add(new AnimationModeEntry(mode));

        FpsCombo.Items.Add("60");
        FpsCombo.Items.Add("120");
        FpsCombo.Items.Add("144");
        FpsCombo.Items.Add("240");

        BuildGameModeButtons();
        BuildAddKeyCombo();

        LoadProfiles();
        LoadFromOverlay();

        SelectTab(tab);

        _suppressEvents = false;
        _ready = true;

        // El idioma puede cambiar también desde el menú del overlay: el panel se
        // refresca aquí para que las etiquetas calculadas no queden obsoletas.
        Loc.Changed += OnLanguageChanged;
        Closed += (_, _) =>
        {
            Loc.Changed -= OnLanguageChanged;
            EndKeyCapture();
        };
    }

    /// <summary>Lleva el foco a una pestaña concreta.</summary>
    public void SelectTab(SettingsTab tab)
    {
        Tabs.SelectedIndex = (int)tab;
        if (Tabs.SelectedIndex < 0) Tabs.SelectedIndex = 0;
    }

    // ------------------------------------------------------------ guardas

    /// <summary>
    /// Condición base de todos los manejadores: la ventana terminó de construirse,
    /// no estamos refrescando controles por código y el overlay existe.
    /// </summary>
    private bool CanApply => _ready && !_suppressEvents && _overlay is not null;

    /// <summary>
    /// <see cref="CanApply"/> más la comprobación de los controles que va a leer el
    /// manejador. Con el XAML reordenado, WPF puede disparar eventos cuando un
    /// control declarado más abajo todavía es nulo; esto lo tolera en vez de caer.
    /// </summary>
    private bool CanApplyWith(params object?[] controls)
    {
        if (!CanApply) return false;

        foreach (var control in controls)
            if (control is null) return false;

        return true;
    }

    // ------------------------------------------------------------ carga

    private void LoadProfiles()
    {
        _suppressEvents = true;

        ProfileCombo.Items.Clear();
        foreach (var name in _store.ListProfiles())
            ProfileCombo.Items.Add(new ProfileEntry(name));

        _suppressEvents = false;
    }

    /// <summary>Sincroniza el desplegable de idioma con el idioma activo.</summary>
    private void SyncLanguageCombo()
    {
        _suppressEvents = true;

        foreach (var item in LanguageCombo.Items.OfType<ComboBoxItem>())
        {
            var language = Loc.Parse(item.Tag as string);
            if (language == Loc.Current)
            {
                LanguageCombo.SelectedItem = item;
                break;
            }
        }

        _suppressEvents = false;
    }

    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!CanApplyWith(LanguageCombo)) return;
        if (LanguageCombo.SelectedItem is not ComboBoxItem { Tag: string tag }) return;

        var language = Loc.Parse(tag);
        if (language == Loc.Current) return;

        // El overlay guarda la preferencia: el idioma es de la aplicación entera,
        // no del panel, y así el menú contextual y el panel quedan sincronizados.
        _overlay.ApplyLanguage(language);
    }

    /// <summary>Reescribe todo lo que no puede usar DynamicResource.</summary>
    private void OnLanguageChanged()
    {
        if (!_ready) return;

        RebuildModeCombo();
        BuildAddKeyCombo();
        SyncLanguageCombo();
        UpdateDerivedLabels();

        // Los resúmenes de la lista de teclas incluyen el nombre de la tecla y su
        // color: ninguno se traduce, pero reasignarlos mantiene la selección viva.
        RefreshKeysListText();

        if (_selectedKey is not null)
            SelectedKeyLabel.Text = Loc.F("Lbl_KeyPrefix", _selectedKey.DisplayLabel);
    }

    private void RebuildModeCombo()
    {
        var previous = (ModeCombo.SelectedItem as AnimationModeEntry)?.Mode;

        _suppressEvents = true;
        ModeCombo.Items.Clear();
        foreach (var mode in Enum.GetValues<AnimationMode>())
            ModeCombo.Items.Add(new AnimationModeEntry(mode));

        if (previous is { } mode2)
            ModeCombo.SelectedItem = ModeEntryFor(mode2);
        _suppressEvents = false;
    }

    private void RefreshKeysListText()
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            entry.Summary = entry.Binding.DisplayLabel + "   " + entry.Binding.Color;

            int index = i;
            _suppressEvents = true;
            KeysList.Items[index] = entry;
            _suppressEvents = false;
        }

        if (KeysList.SelectedIndex >= 0)
        {
            _suppressEvents = true;
            KeysList.SelectedIndex = Math.Min(KeysList.SelectedIndex, Math.Max(0, _entries.Count - 1));
            _suppressEvents = false;
        }
    }

    private void BuildGameModeButtons()
    {
        GameModePanel.Children.Clear();

        for (int columns = 1; columns <= 12; columns++)
        {
            int n = columns;
            var button = new Button
            {
                Content = $"{n}K",
                Tag = n,
                Padding = new Thickness(12, 4, 12, 4)
            };
            button.Click += GameModeButton_Click;
            GameModePanel.Children.Add(button);
        }
    }

    private void LoadFromOverlay()
    {
        _working = _overlay.Profile.Clone();

        _suppressEvents = true;

        foreach (ProfileEntry entry in ProfileCombo.Items)
        {
            if (!string.Equals(entry.Name, _working.Name, StringComparison.OrdinalIgnoreCase)) continue;

            ProfileCombo.SelectedItem = entry;
            break;
        }

        ClickThroughCheck.IsChecked = _overlay.ClickThrough;
        EditingCheck.IsChecked = _overlay.Editing;
        MetricsCheck.IsChecked = _overlay.MetricsPanelVisible;

        var anim = _working.Animation;
        LabelsCheck.IsChecked = anim.ShowLabels;
        CountersCheck.IsChecked = anim.ShowCounters;
        KpsCheck.IsChecked = anim.ShowKps;
        TotalCheck.IsChecked = anim.ShowTotal;
        PeakCheck.IsChecked = anim.ShowPeak;
        MouseCheck.IsChecked = _working.CaptureMouseButtons;

        ModeCombo.SelectedItem = ModeEntryFor(anim.Mode);
        FpsCombo.SelectedItem = anim.ClampedFps.ToString();

        OpacitySlider.Value = Math.Clamp(anim.BackgroundOpacity, 0, 1);
        RadiusSlider.Value = Math.Clamp(anim.KeyCornerRadius, 0, 48);
        GlowSlider.Value = Math.Clamp(anim.GlowStrength, 0, 2);
        PulseDecaySlider.Value = Math.Clamp(anim.PulseDecaySeconds, 0.02, 1.5);
        PopAmountSlider.Value = Math.Clamp(anim.ScalePopAmount, 0, 0.8);
        RippleSlider.Value = Math.Clamp(anim.RippleDuration, 0.05, 1.5);

        LaneSpeedSlider.Value = Math.Clamp(anim.LaneGrowthSpeed, 60, 900);
        LaneScrollSlider.Value = Math.Clamp(anim.LaneScrollSpeed, 60, 1600);
        LaneHeightSlider.Value = Math.Clamp(anim.LaneMaxHeight, 10, 220);
        LaneFadeSlider.Value = Math.Clamp(anim.LaneFadeSeconds, 0, 1);

        NeonDurationSlider.Value = Math.Clamp(anim.NeonRingDuration, 0.1, 1.5);
        NeonScaleSlider.Value = Math.Clamp(anim.NeonRingMaxScale, 0, 1.5);
        ShakeAmountSlider.Value = Math.Clamp(anim.ShakeAmount, 0, 20);
        ShakeFrequencySlider.Value = Math.Clamp(anim.ShakeFrequency, 10, 120);
        FillRiseSlider.Value = Math.Clamp(anim.FillRiseSeconds, 0.03, 1.5);
        FillFadeSlider.Value = Math.Clamp(anim.FillFadeSeconds, 0.03, 1.5);
        FlashDecaySlider.Value = Math.Clamp(anim.FlashDuration, 0.02, 0.6);
        FlashStrengthSlider.Value = Math.Clamp(anim.FlashStrength, 0, 1);
        SweepDurationSlider.Value = Math.Clamp(anim.SweepDuration, 0.1, 1.5);
        SweepWidthSlider.Value = Math.Clamp(anim.SweepWidth, 0.1, 1);
        HeartbeatPeriodSlider.Value = Math.Clamp(anim.HeartbeatPeriod, 0.25, 2);
        HeartbeatStrengthSlider.Value = Math.Clamp(anim.HeartbeatStrength, 0, 2);

        LabelFontSlider.Value = Math.Clamp(anim.LabelFontSize, 8, 64);
        FooterFontSlider.Value = Math.Clamp(anim.FooterFontSize, 6, 32);
        LabelColorBox.Text = anim.LabelColor;
        FooterColorBox.Text = anim.FooterColor;

        HudColorBox.Text = anim.HudBackgroundColor;
        HudOpacitySlider.Value = Math.Clamp(anim.HudOpacity, 0.05, 1);

        ChromaCheck.IsChecked = anim.ChromaKeyEnabled;
        ChromaColorBox.Text = anim.ChromaKeyColor;
        ChromaColorBox.IsEnabled = anim.ChromaKeyEnabled;

        ScaleSlider.Value = Math.Clamp(_working.ClampedScale * 100, 25, 400);
        PaddingSlider.Value = Math.Clamp(_working.Padding, 0, 120);

        bool autoCanvas = _working.CanvasWidth is null || _working.CanvasHeight is null;
        AutoCanvasCheck.IsChecked = autoCanvas;
        UpdateCanvasBoxes();

        HotkeyLabel.Text = Loc.F("Hotkey_Reset", new Core.Input.HotkeyMatcher(_working.ResetHotkey).Spec);

        _suppressEvents = false;

        RefreshKeyList();
        UpdateDerivedLabels();
        SyncLanguageCombo();
    }

    private void RefreshKeyList()
    {
        // Se ordena la propia colección (no solo la vista) por posición para que el
        // índice de la lista coincida siempre con el orden en que pinta el overlay.
        var ordered = _working.Keys
            .OrderBy(k => Math.Round(k.Y))
            .ThenBy(k => Math.Round(k.X))
            .ToList();

        _working.Keys.Clear();
        _working.Keys.AddRange(ordered);

        _entries.Clear();
        KeysList.Items.Clear();

        foreach (var key in _working.Keys)
        {
            var entry = new KeyEntry(key);
            _entries.Add(entry);
            KeysList.Items.Add(entry);
        }

        if (_entries.Count > 0) KeysList.SelectedIndex = 0;
        else _selectedKey = null;
    }

    private void UpdateDerivedLabels()
    {
        ScaleLabel.Text = Loc.F("Lbl_Scale", ScaleSlider.Value.ToString("0"));
        PaddingLabel.Text = Loc.F("Lbl_Padding", PaddingSlider.Value.ToString("0"));

        var contentWidth = _working.Keys.Count == 0
            ? 64
            : Math.Ceiling((_working.Keys.Max(k => k.X + k.Width) + _working.Padding) * _working.ClampedScale);
        var contentHeight = _working.Keys.Count == 0
            ? 64
            : Math.Ceiling((_working.Keys.Max(k => k.Y + k.Height) + _working.Padding) * _working.ClampedScale);

        CanvasInfoLabel.Text = Loc.F(
            "Label_CanvasInfo",
            contentWidth.ToString("0"),
            contentHeight.ToString("0"),
            _working.ContentWidth.ToString("0"),
            _working.ContentHeight.ToString("0"));

        LayoutInfoLabel.Text = _working.Keys.Count == 0
            ? Loc.T("Label_NoKeys")
            : Loc.F(
                "Label_LayoutInfo",
                _working.Keys.Count.ToString(),
                _working.Keys.Select(k => k.X).Distinct().Count().ToString(),
                _working.Keys.Max(k => k.Height).ToString("0"));
    }

    private void UpdateCanvasBoxes()
    {
        bool auto = AutoCanvasCheck.IsChecked != false;

        CanvasWidthBox.IsEnabled = !auto;
        CanvasHeightBox.IsEnabled = !auto;

        CanvasWidthBox.Text = _working.ContentWidth.ToString("0");
        CanvasHeightBox.Text = _working.ContentHeight.ToString("0");
    }

    // ------------------------------------------------------------ perfil

    private void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!CanApplyWith(ProfileCombo)) return;
        if (ProfileCombo.SelectedItem is not ProfileEntry entry) return;

        var loaded = _store.Load(entry.Name);
        if (loaded is null) return;

        _overlay.SetProfile(loaded);
        LoadFromOverlay();
    }

    private void ReloadButton_Click(object sender, RoutedEventArgs e)
    {
        LoadProfiles();
        LoadFromOverlay();
    }

    // ------------------------------------------------------------ toggles

    private void ClickThrough_Changed(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(ClickThroughCheck, EditingCheck)) return;

        bool enabled = ClickThroughCheck.IsChecked == true;
        _overlay.SetClickThrough(enabled);

        if (enabled && EditingCheck.IsChecked == true)
        {
            _suppressEvents = true;
            EditingCheck.IsChecked = false;
            _suppressEvents = false;
        }
    }

    private void Editing_Changed(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(EditingCheck, ClickThroughCheck)) return;

        bool editing = EditingCheck.IsChecked == true;
        _overlay.SetEditing(editing);

        if (editing)
        {
            _suppressEvents = true;
            ClickThroughCheck.IsChecked = false;
            _suppressEvents = false;
        }
    }

    private void Metrics_Changed(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(MetricsCheck)) return;
        _overlay.MetricsPanelVisible = MetricsCheck.IsChecked == true;
    }

    private void Chroma_Changed(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(ChromaCheck, ChromaColorBox)) return;

        _working.Animation.ChromaKeyEnabled = ChromaCheck.IsChecked == true;
        ChromaColorBox.IsEnabled = ChromaCheck.IsChecked == true;
        ApplyLive();
    }

    // ------------------------------------------------------------ visual

    private void Visual_Changed(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(
                ModeCombo, FpsCombo,
                OpacitySlider, RadiusSlider, GlowSlider, PulseDecaySlider,
                PopAmountSlider, RippleSlider,
                LaneSpeedSlider, LaneScrollSlider, LaneHeightSlider, LaneFadeSlider,
                NeonDurationSlider, NeonScaleSlider, ShakeAmountSlider, ShakeFrequencySlider,
                FillRiseSlider, FillFadeSlider, FlashDecaySlider, FlashStrengthSlider,
                SweepDurationSlider, SweepWidthSlider, HeartbeatPeriodSlider, HeartbeatStrengthSlider,
                LabelsCheck, CountersCheck, KpsCheck, TotalCheck, PeakCheck,
                LabelFontSlider, FooterFontSlider, LabelColorBox, FooterColorBox,
                HudColorBox, HudOpacitySlider, ChromaColorBox, MouseCheck))
            return;

        var anim = _working.Animation;

        if (ModeCombo.SelectedItem is AnimationModeEntry modeEntry)
            anim.Mode = modeEntry.Mode;

        if (FpsCombo.SelectedItem is string fps && int.TryParse(fps, out int value))
            anim.TargetFps = value;

        anim.BackgroundOpacity = Math.Clamp(OpacitySlider.Value, 0, 1);
        anim.KeyCornerRadius = RadiusSlider.Value;
        anim.GlowStrength = GlowSlider.Value;
        anim.PulseDecaySeconds = PulseDecaySlider.Value;
        anim.ScalePopAmount = PopAmountSlider.Value;
        anim.RippleDuration = RippleSlider.Value;

        anim.LaneGrowthSpeed = LaneSpeedSlider.Value;
        anim.LaneScrollSpeed = LaneScrollSlider.Value;
        anim.LaneMaxHeight = LaneHeightSlider.Value;
        anim.LaneFadeSeconds = LaneFadeSlider.Value;

        anim.NeonRingDuration = NeonDurationSlider.Value;
        anim.NeonRingMaxScale = NeonScaleSlider.Value;
        anim.ShakeAmount = ShakeAmountSlider.Value;
        anim.ShakeFrequency = ShakeFrequencySlider.Value;
        anim.FillRiseSeconds = FillRiseSlider.Value;
        anim.FillFadeSeconds = FillFadeSlider.Value;
        anim.FlashDuration = FlashDecaySlider.Value;
        anim.FlashStrength = FlashStrengthSlider.Value;
        anim.SweepDuration = SweepDurationSlider.Value;
        anim.SweepWidth = SweepWidthSlider.Value;
        anim.HeartbeatPeriod = HeartbeatPeriodSlider.Value;
        anim.HeartbeatStrength = HeartbeatStrengthSlider.Value;

        anim.ShowLabels = LabelsCheck.IsChecked == true;
        anim.ShowCounters = CountersCheck.IsChecked == true;
        anim.ShowKps = KpsCheck.IsChecked == true;
        anim.ShowTotal = TotalCheck.IsChecked == true;
        anim.ShowPeak = PeakCheck.IsChecked == true;

        anim.LabelFontSize = LabelFontSlider.Value;
        anim.FooterFontSize = FooterFontSlider.Value;
        if (Rgba.TryParse(LabelColorBox.Text, out _)) anim.LabelColor = LabelColorBox.Text.Trim();
        if (Rgba.TryParse(FooterColorBox.Text, out _)) anim.FooterColor = FooterColorBox.Text.Trim();

        if (Rgba.TryParse(HudColorBox.Text, out _)) anim.HudBackgroundColor = HudColorBox.Text.Trim();
        anim.HudOpacity = HudOpacitySlider.Value;

        if (Rgba.TryParse(ChromaColorBox.Text, out _)) anim.ChromaKeyColor = ChromaColorBox.Text.Trim();

        _working.CaptureMouseButtons = MouseCheck.IsChecked == true;

        ApplyLive();
    }

    // ------------------------------------------------------------ tamaño

    private void Size_Changed(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(ScaleSlider, PaddingSlider, AutoCanvasCheck)) return;

        _working.KeyScale = Math.Clamp(ScaleSlider.Value / 100.0, 0.25, 4.0);
        _working.Padding = PaddingSlider.Value;

        // Con canvas automático el tamaño se recalcula solo; refrescamos los cuadros.
        if (AutoCanvasCheck.IsChecked == true) UpdateCanvasBoxes();

        UpdateDerivedLabels();
        ApplyLive();
    }

    private void ScalePreset_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(ScaleSlider)) return;
        if (sender is not Button { Tag: string raw }) return;
        if (!double.TryParse(raw, out double factor)) return;

        ScaleSlider.Value = Math.Clamp(factor * 100, 25, 400);
    }

    private void AutoCanvas_Changed(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(AutoCanvasCheck)) return;

        if (AutoCanvasCheck.IsChecked == true)
        {
            _working.CanvasWidth = null;
            _working.CanvasHeight = null;
        }
        else
        {
            _working.CanvasWidth = _working.ContentWidth;
            _working.CanvasHeight = _working.ContentHeight;
        }

        _suppressEvents = true;
        UpdateCanvasBoxes();
        _suppressEvents = false;

        UpdateDerivedLabels();
        ApplyLive();
    }

    private void CanvasSize_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!CanApplyWith(CanvasWidthBox, CanvasHeightBox, AutoCanvasCheck)) return;
        if (AutoCanvasCheck.IsChecked != false) return;

        if (double.TryParse(CanvasWidthBox.Text, out double w) && w >= 16)
            _working.CanvasWidth = w;
        else
            _working.CanvasWidth = null;

        if (double.TryParse(CanvasHeightBox.Text, out double h) && h >= 16)
            _working.CanvasHeight = h;
        else
            _working.CanvasHeight = null;

        UpdateDerivedLabels();
        ApplyLive();
    }

    private void FitContent_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(AutoCanvasCheck)) return;

        _working.CanvasWidth = null;
        _working.CanvasHeight = null;

        _suppressEvents = true;
        AutoCanvasCheck.IsChecked = true;
        UpdateCanvasBoxes();
        _suppressEvents = false;

        UpdateDerivedLabels();
        ApplyLive();
    }

    private void CenterLayout_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApply) return;
        if (_working.Keys.Count == 0) return;

        double minX = _working.Keys.Min(k => k.X);
        double minY = _working.Keys.Min(k => k.Y);
        if (minX == 0 && minY == 0) return;

        foreach (var key in _working.Keys)
        {
            key.X -= minX;
            key.Y -= minY;
        }

        RefreshKeyList();
        UpdateDerivedLabels();
        ApplyLive();
    }

    // ------------------------------------------------------------ teclas

    private void GameModeButton_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApply) return;
        if (sender is not Button { Tag: int columns }) return;

        var generated = FactoryPresets.GameMode(columns);

        if (_overlay.HasUnsavedChanges)
        {
            var answer = MessageBox.Show(
                Loc.F("Msg_UnsavedLayout", columns),
                Loc.T("Product_Name"),
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.OK) return;
        }

        _overlay.ApplyGameMode(() => generated);
        LoadFromOverlay();
    }

    private void KeysList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _suppressEvents = true;

        _selectedKey = (KeysList.SelectedItem as KeyEntry)?.Binding;

        if (_selectedKey is not null)
        {
            SelectedKeyLabel.Text = Loc.F("Lbl_KeyPrefix", _selectedKey.DisplayLabel);
            LabelBox.Text = _selectedKey.Label;
            ColorBox.Text = _selectedKey.Color;
            WidthBox.Text = _selectedKey.Width.ToString("0");
            HeightBox.Text = _selectedKey.Height.ToString("0");
            XBox.Text = _selectedKey.X.ToString("0");
            YBox.Text = _selectedKey.Y.ToString("0");
            KeyRadiusSlider.Value = Math.Clamp(_selectedKey.CornerRadius, 0, 48);
        }
        else
        {
            SelectedKeyLabel.Text = Loc.T("Lbl_SelectKey");
        }

        _suppressEvents = false;
    }

    private void KeyField_Changed(object sender, TextChangedEventArgs e)
    {
        if (_suppressEvents || _selectedKey is null) return;

        _selectedKey.Label = LabelBox.Text;

        if (double.TryParse(WidthBox.Text, out double w)) _selectedKey.Width = Math.Max(8, w);
        if (double.TryParse(HeightBox.Text, out double h)) _selectedKey.Height = Math.Max(8, h);
        if (double.TryParse(XBox.Text, out double x)) _selectedKey.X = Math.Max(0, x);
        if (double.TryParse(YBox.Text, out double y)) _selectedKey.Y = Math.Max(0, y);

        RefreshSelectedSummary();
        ApplyLive();
    }

    private void KeyRadius_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || _selectedKey is null) return;

        _selectedKey.CornerRadius = KeyRadiusSlider.Value;
        ApplyLive();
    }

    private void ColorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!CanApplyWith(ColorBox)) return;

        bool valid = Rgba.TryParse(ColorBox.Text, out _);
        ColorBox.BorderBrush = valid
            ? new SolidColorBrush(Color.FromRgb(0x2E, 0x36, 0x44))
            : Brushes.IndianRed;

        if (!valid || _selectedKey is null) return;

        _selectedKey.Color = ColorBox.Text.Trim();
        RefreshSelectedSummary();
        ApplyLive();
    }

    private void ApplyColorToAll_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(ColorBox)) return;
        if (_selectedKey is null) return;
        if (!Rgba.TryParse(ColorBox.Text, out _))
        {
            MessageBox.Show(Loc.T("Msg_InvalidColor"), Loc.T("Product_Name"));
            return;
        }

        foreach (var key in _working.Keys)
            key.Color = _selectedKey.Color;

        RefreshKeyList();
        ApplyLive();
    }

    private void RefreshSelectedSummary()
    {
        if (KeysList.SelectedItem is not KeyEntry entry) return;

        entry.Summary = entry.Binding.DisplayLabel + "   " + entry.Binding.Color;

        // Reemplazar el ítem en su índice fuerza el redibujado del texto sin
        // reasignar toda la colección (que perdería la selección).
        int index = KeysList.SelectedIndex;
        if (index < 0) return;

        var updated = new KeyEntry(entry.Binding) { Summary = entry.Summary };
        _entries[index] = updated;

        _suppressEvents = true;
        KeysList.Items[index] = updated;
        KeysList.SelectedIndex = index;
        _suppressEvents = false;
    }

    private void ResetCounters_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApply) return;
        _overlay.ResetCounters();
    }

    // ------------------------------------------------------------ añadir teclas

    /// <summary>
    /// Rellena el desplegable con todas las teclas conocidas, agrupadas. El
    /// primer elemento de cada grupo es un encabezado deshabilitado.
    /// </summary>
    private void BuildAddKeyCombo()
    {
        _suppressEvents = true;
        AddKeyCombo.Items.Clear();

        foreach (var group in Core.Input.VirtualKeys.GroupOrder)
        {
            var items = Core.Input.VirtualKeys
                .Catalog()
                .Where(p => p.Group == group)
                .ToList();

            if (items.Count == 0) continue;

            AddKeyCombo.Items.Add(new AddKeyEntry(group, -1,
                Loc.T("Grp_" + group), IsHeader: true));

            foreach (var (g, vk) in items)
                AddKeyCombo.Items.Add(new AddKeyEntry(g, vk,
                    Core.Input.VirtualKeys.GetDisplayName(vk), IsHeader: false));
        }

        AddKeyCombo.SelectedIndex = -1;
        _suppressEvents = false;
    }

    private void AddKeyCapture_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApply) return;
        BeginKeyCapture();
    }

    private void AddKeyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!CanApply) return;
        if (AddKeyCombo.SelectedItem is not AddKeyEntry { IsHeader: false } entry) return;

        // El índice vuelve a -1 para que la misma tecla se pueda elegir otra vez.
        _suppressEvents = true;
        AddKeyCombo.SelectedIndex = -1;
        _suppressEvents = false;

        AddKey(entry.VirtualKey);
    }

    private void RemoveKey_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApply) return;
        if (_selectedKey is null)
        {
            MessageBox.Show(Loc.T("Lbl_SelectKey"), Loc.T("Product_Name"));
            return;
        }

        _working.Keys.Remove(_selectedKey);
        _selectedKey = null;
        RefreshKeyList();
        ApplyLive();
    }

    /// <summary>
    /// Crea un binding nuevo para el VK con una posición libre a la derecha del
    /// layout. Si la tecla ya existe se avisa y se selecciona en vez de duplicar.
    /// </summary>
    private void AddKey(int virtualKey)
    {
        if (virtualKey <= 0) return;

        if (_working.Find(virtualKey) is { } existing)
        {
            MessageBox.Show(
                Loc.F("Msg_KeyAlreadyExists", Core.Input.VirtualKeys.GetDisplayName(virtualKey)),
                Loc.T("Product_Name"));
            SelectBinding(existing);
            return;
        }

        double width = _working.Keys.Count > 0 ? _working.Keys[0].Width : 64;
        double height = _working.Keys.Count > 0 ? _working.Keys[0].Height : 64;

        // La tecla nueva va a la derecha de la fila superior, con el mismo hueco
        // que separa las teclas existentes (o 10 px si aún no hay ninguna).
        double gap = GapBetweenKeys();
        double x = _working.Keys.Count > 0
            ? _working.Keys.Where(k => k.Y == _working.Keys[0].Y).Max(k => k.X + k.Width) + gap
            : 0;
        double y = _working.Keys.Count > 0 ? _working.Keys[0].Y : 0;

        var binding = new KeyBinding
        {
            VirtualKey = virtualKey,
            Width = width,
            Height = height,
            X = x,
            Y = y,
            CornerRadius = _working.Keys.Count > 0 ? _working.Keys[0].CornerRadius : 12,
            Color = _selectedKey?.Color ?? "#FF53D8FF"
        };

        _working.Keys.Add(binding);
        RefreshKeyList();
        SelectBinding(binding);
        ApplyLive();
    }

    /// <summary>
    /// Devuelve la separación horizontal habitual entre teclas, estimada a partir
    /// de la fila con más teclas. Si no hay datos suficientes usa 10 px.
    /// </summary>
    private double GapBetweenKeys()
    {
        var row = _working.Keys
            .GroupBy(k => k.Y)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault();

        if (row is null) return 10;

        var sorted = row.OrderBy(k => k.X).ToList();
        if (sorted.Count < 2) return 10;

        var gaps = new List<double>();
        for (int i = 1; i < sorted.Count; i++)
        {
            double g = sorted[i].X - (sorted[i - 1].X + sorted[i - 1].Width);
            if (g > 0.5) gaps.Add(g);
        }

        return gaps.Count == 0 ? 10 : Math.Round(gaps.Average());
    }

    /// <summary>Selecciona en la lista el binding indicado (tras añadirlo).</summary>
    private void SelectBinding(KeyBinding binding)
    {
        int index = _working.Keys.IndexOf(binding);
        if (index < 0) return;

        KeysList.SelectedIndex = index;
        KeysList.ScrollIntoView(KeysList.SelectedItem);
    }

    // ------------------------------------------------------------ aplicar

    /// <summary>
    /// Aplica la copia de trabajo al overlay sin persistir. Se usa un refresco de
    /// estilo para no perder contadores ni reconstruir los visuales en cada clic.
    /// </summary>
    private void ApplyLive()
    {
        _overlay.RefreshProfileStyle(_working);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApply) return;

        _working.Name = _overlay.Profile.Name;
        _store.Save(_working);
        _overlay.SetProfile(_working.Clone());

        MessageBox.Show(
            Loc.F("Msg_SaveOk", _store.PathFor(_working.Name)),
            Loc.T("Product_Name"));
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private sealed record ProfileEntry(string Name)
    {
        public override string ToString() => Name;
    }

    /// <summary>
    /// Entrada del desplegable «Motor de animación»: etiqueta traducida y, entre
    /// paréntesis, el nombre técnico del enum (el que viaja al JSON del perfil).
    /// </summary>
    private sealed record AnimationModeEntry(AnimationMode Mode)
    {
        public override string ToString() => $"{LabelFor(Mode)} ({Mode})";
    }

    /// <summary>Nombre legible del motor de animación, en el idioma activo.</summary>
    private static string LabelFor(AnimationMode mode) => Loc.T("Engine_" + mode);

    /// <summary>Busca la entrada del desplegable que corresponde a un motor.</summary>
    private AnimationModeEntry? ModeEntryFor(AnimationMode mode)
    {
        foreach (AnimationModeEntry entry in ModeCombo.Items)
            if (entry.Mode == mode) return entry;

        return null;
    }

    /// <summary>Entrada del desplegable de teclas: encabezado de grupo o tecla.</summary>
    private sealed record AddKeyEntry(string Group, int VirtualKey, string Label, bool IsHeader)
    {
        public override string ToString() => IsHeader ? "— " + Label + " —" : Label;
    }

    private sealed class KeyEntry
    {
        public KeyEntry(KeyBinding binding)
        {
            Binding = binding;
            Summary = binding.DisplayLabel + "   " + binding.Color;
        }

        public KeyBinding Binding { get; }
        public string Summary { get; set; }
        public override string ToString() => Summary;
    }
}
