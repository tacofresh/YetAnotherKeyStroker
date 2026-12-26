using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using KeyOverlay.App.Controls;
using KeyOverlay.App.Localization;
using KeyOverlay.App.Rendering;
using KeyOverlay.Core.Animation;
using KeyOverlay.Core.Bridge;
using KeyOverlay.Core.Models;
using KeyOverlay.Core.Storage;
using Microsoft.Win32;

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

    /// <summary>Paneles de sliders propios de cada motor de animación.</summary>
    private readonly Dictionary<AnimationMode, FrameworkElement> _modePanels = new();

    private AnimationMode _shownMode;
    private bool _otherModesOpen;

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

    /// <summary>Refresca el estado del puente de combo mientras el panel está abierto.</summary>
    private readonly DispatcherTimer _comboTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    /// <summary>Fondo del cuadro de ruta cuando hay texto sin confirmar.</summary>
    private static readonly Brush _dirtyPathBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0x4F, 0x9C, 0xFF)));

    private static Brush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    public SettingsWindow(OverlayWindow overlay, SettingsTab tab = SettingsTab.Visual)
    {
        // Se asigna ANTES de InitializeComponent: los manejadores del XAML pueden
        // dispararse durante la carga y necesitan un overlay válido.
        _overlay = overlay;

        InitializeComponent();

        InitModePanels();

        foreach (var mode in Enum.GetValues<AnimationMode>())
            ModeCombo.Items.Add(new AnimationModeEntry(mode));

        RebuildBorderAnimCombo();
        RebuildNoteCombos();
        RebuildComboAnimCombo();
        RebuildHudStyleCombo();
        RebuildFontCombos();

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
            _comboTimer.Stop();
        };

        // La línea de estado del puente se refresca sola mientras el panel está abierto.
        _comboTimer.Tick += ComboStateTimer_Tick;
        _comboTimer.Start();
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
        RebuildBorderAnimCombo();
        RebuildNoteCombos();
        RebuildComboAnimCombo();
        RebuildHudStyleCombo();
        RebuildFontCombos();
        BuildAddKeyCombo();
        UpdateOtherModesToggle();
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

    /// <summary>Asocia cada motor con su panel de sliders propios.</summary>
    private void InitModePanels()
    {
        _modePanels[AnimationMode.ScrollingLane] = LanePanel;
        _modePanels[AnimationMode.PulseGlow] = PulsePanel;
        _modePanels[AnimationMode.ScalePopRipple] = PopPanel;
        _modePanels[AnimationMode.NeonEdge] = NeonPanel;
        _modePanels[AnimationMode.ImpactShake] = ImpactPanel;
        _modePanels[AnimationMode.RippleFill] = FillPanel;
        _modePanels[AnimationMode.BeatFlash] = FlashPanel;
        _modePanels[AnimationMode.LightSweep] = SweepPanel;
        _modePanels[AnimationMode.HeartbeatPulse] = HeartbeatPanel;
        UpdateOtherModesToggle();
    }

    /// <summary>
    /// Coloca el panel del motor activo debajo de Presentación y el resto dentro
    /// del desplegable «Otros motores», para no mostrar 27 sliders de golpe.
    /// </summary>
    private void SyncModePanels(AnimationMode mode)
    {
        _shownMode = mode;

        foreach (var panel in _modePanels.Values)
            if (panel.Parent is Panel parent) parent.Children.Remove(panel);

        foreach (var (panelMode, panel) in _modePanels)
            (panelMode == mode ? ActiveModeHost : OtherModesHost).Children.Add(panel);

        bool hasOthers = OtherModesHost.Children.Count > 0;
        OtherModesToggle.Visibility = hasOthers ? Visibility.Visible : Visibility.Collapsed;
        OtherModesHost.Visibility = hasOthers && _otherModesOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateOtherModesToggle()
    {
        OtherModesToggle.Content = (_otherModesOpen ? "▾ " : "▸ ") + Loc.T("Btn_OtherModes");
    }

    private void OtherModesToggle_Click(object sender, RoutedEventArgs e)
    {
        _otherModesOpen = !_otherModesOpen;
        OtherModesHost.Visibility = _otherModesOpen ? Visibility.Visible : Visibility.Collapsed;
        UpdateOtherModesToggle();
    }

    /// <summary>Rellena «Animación del marco» conservando la entrada seleccionada.</summary>
    private void RebuildBorderAnimCombo()
    {
        var previous = (BorderAnimCombo.SelectedItem as BorderAnimationEntry)?.Mode
            ?? _selectedKey?.BorderAnimation
            ?? BorderAnimationMode.Auto;

        bool wasSuppressed = _suppressEvents;
        _suppressEvents = true;
        BorderAnimCombo.Items.Clear();
        foreach (var mode in Enum.GetValues<BorderAnimationMode>())
            BorderAnimCombo.Items.Add(new BorderAnimationEntry(mode));

        BorderAnimCombo.SelectedItem = BorderAnimEntryFor(previous);
        _suppressEvents = wasSuppressed;
    }

    private void BorderAnim_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!CanApplyWith(BorderAnimCombo) || _selectedKey is null) return;
        if (BorderAnimCombo.SelectedItem is not BorderAnimationEntry entry) return;

        _selectedKey.BorderAnimation = entry.Mode;
        ApplyLive();
    }

    /// <summary>Rellena el desplegable del aspecto del HUD conservando la selección.</summary>
    private void RebuildHudStyleCombo()
    {
        var previous = (HudStyleCombo.SelectedItem as HudStyleEntry)?.Style
            ?? _working.Animation.HudStyle;

        bool wasSuppressed = _suppressEvents;
        _suppressEvents = true;

        HudStyleCombo.Items.Clear();
        foreach (var style in Enum.GetValues<HudStyle>())
            HudStyleCombo.Items.Add(new HudStyleEntry(style));
        HudStyleCombo.SelectedItem = HudStyleEntryFor(previous);

        var previousAlignment = (HudAlignmentCombo.SelectedItem as HudAlignmentEntry)?.Alignment
            ?? _working.Animation.HudAlignment;

        HudAlignmentCombo.Items.Clear();
        foreach (var alignment in Enum.GetValues<HudAlignment>())
            HudAlignmentCombo.Items.Add(new HudAlignmentEntry(alignment));
        HudAlignmentCombo.SelectedItem = HudAlignmentEntryFor(previousAlignment);

        _suppressEvents = wasSuppressed;
    }

    /// <summary>Rellena los desplegables de notas (estilo y dirección) conservando la selección.</summary>
    private void RebuildNoteCombos()
    {
        var previousStyle = (NoteStyleCombo.SelectedItem as NoteStyleEntry)?.Style
            ?? _working.Animation.NoteStyle;
        var previousDirection = (NoteDirectionCombo.SelectedItem as NoteDirectionEntry)?.Direction
            ?? _working.Animation.NoteDirection;

        bool wasSuppressed = _suppressEvents;
        _suppressEvents = true;

        NoteStyleCombo.Items.Clear();
        foreach (var style in Enum.GetValues<NoteStyle>())
            NoteStyleCombo.Items.Add(new NoteStyleEntry(style));
        NoteStyleCombo.SelectedItem = NoteStyleEntryFor(previousStyle);

        NoteDirectionCombo.Items.Clear();
        foreach (var direction in Enum.GetValues<NoteScrollDirection>())
            NoteDirectionCombo.Items.Add(new NoteDirectionEntry(direction));
        NoteDirectionCombo.SelectedItem = NoteDirectionEntryFor(previousDirection);

        _suppressEvents = wasSuppressed;
    }

    /// <summary>Rellena los desplegables de animación de las tres partes del combo.</summary>
    private void RebuildComboAnimCombo()
    {
        if (ComboNumberAnimCombo is null) return;

        var hud = _working.Animation.ComboHud ?? new ComboHudSettings();
        var current = new[]
        {
            (ComboNumberAnimCombo, hud.Number.Style),
            (ComboStatsAnimCombo, hud.Stats.Style),
            (ComboMissAnimCombo, hud.Miss.Style)
        };

        bool wasSuppressed = _suppressEvents;
        _suppressEvents = true;

        foreach (var (combo, fallback) in current)
        {
            var previous = (combo.SelectedItem as ComboAnimEntry)?.Style ?? fallback;
            combo.Items.Clear();
            foreach (var style in Enum.GetValues<ComboAnimationStyle>())
                combo.Items.Add(new ComboAnimEntry(style));
            combo.SelectedItem = ComboAnimEntryFor(combo, previous);
        }

        _suppressEvents = wasSuppressed;
    }

    /// <summary>Rellena los desplegables de tipografía con las fuentes instaladas.</summary>
    private void RebuildFontCombos()
    {
        if (LabelFontCombo is null) return;

        var combos = new[] { LabelFontCombo, FooterFontCombo, HudFontCombo, ComboFontCombo };
        var selected = new[]
        {
            (LabelFontCombo.SelectedItem as FontEntry)?.Name ?? _working.Animation.LabelFontFamily,
            (FooterFontCombo.SelectedItem as FontEntry)?.Name ?? _working.Animation.FooterFontFamily,
            (HudFontCombo.SelectedItem as FontEntry)?.Name ?? _working.Animation.HudFontFamily,
            (ComboFontCombo.SelectedItem as FontEntry)?.Name ?? _working.Animation.ComboHud?.FontFamily ?? ""
        };

        bool wasSuppressed = _suppressEvents;
        _suppressEvents = true;

        var entries = BuildFontEntries();
        for (int i = 0; i < combos.Length; i++)
        {
            combos[i].ItemsSource = entries;
            combos[i].SelectedIndex = IndexOfFont(entries, selected[i]);
        }

        _suppressEvents = wasSuppressed;
    }

    /// <summary>«Predeterminada» + todas las familias instaladas, ya ordenadas.</summary>
    private static List<FontEntry> BuildFontEntries()
    {
        var entries = new List<FontEntry>
        {
            new(string.Empty, Loc.T("Font_Default"), new FontFamily(FontChoice.LabelDefault))
        };

        foreach (var family in FontChoice.InstalledFamilies())
            entries.Add(new FontEntry(family.Source, family.Source, family));

        return entries;
    }

    private static int IndexOfFont(IReadOnlyList<FontEntry> entries, string name)
    {
        for (int i = 0; i < entries.Count; i++)
            if (string.Equals(entries[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
        return 0;
    }

    /// <summary>Elige en el desplegable el renglón guardado en el perfil.</summary>
    private static void SelectFont(ComboBox combo, string name)
    {
        foreach (var item in combo.Items)
        {
            if (item is FontEntry entry && string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    /// <summary>Nombre elegido en un desplegable de tipografía; vacío es «Predeterminada».</summary>
    private static string SelectedFont(ComboBox combo) =>
        (combo.SelectedItem as FontEntry)?.Name ?? string.Empty;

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
        SyncModePanels(anim.Mode);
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

        NotesCheck.IsChecked = anim.ShowNotes;
        NoteStyleCombo.SelectedItem = NoteStyleEntryFor(anim.NoteStyle);
        NoteDirectionCombo.SelectedItem = NoteDirectionEntryFor(anim.NoteDirection);
        NoteSpeedSlider.Value = Math.Clamp(anim.NoteSpeed, 40, 600);
        NoteSizeSlider.Value = Math.Clamp(anim.NoteSize, 6, 36);
        NoteOpacitySlider.Value = Math.Clamp(anim.NoteOpacity, 0.1, 1);

        bool autoBand = !(anim.NoteBandHeight > 0);
        NoteBandAutoCheck.IsChecked = autoBand;
        NoteBandSlider.IsEnabled = !autoBand;
        NoteBandSlider.Value = autoBand
            ? Math.Clamp(NoteField.AutoBandHeight(anim), NoteBandSlider.Minimum, NoteBandSlider.Maximum)
            : Math.Clamp(anim.NoteBandHeight, NoteBandSlider.Minimum, NoteBandSlider.Maximum);

        LabelFontSlider.Value = Math.Clamp(anim.LabelFontSize, 8, 64);
        FooterFontSlider.Value = Math.Clamp(anim.FooterFontSize, 6, 32);
        SelectFont(LabelFontCombo, anim.LabelFontFamily);
        SelectFont(FooterFontCombo, anim.FooterFontFamily);
        SelectFont(HudFontCombo, anim.HudFontFamily);
        HudBoldCheck.IsChecked = anim.HudFontBold;
        HudItalicCheck.IsChecked = anim.HudFontItalic;
        LabelBoldCheck.IsChecked = anim.LabelFontBold;
        LabelItalicCheck.IsChecked = anim.LabelFontItalic;
        FooterBoldCheck.IsChecked = anim.FooterFontBold;
        FooterItalicCheck.IsChecked = anim.FooterFontItalic;
        LabelColorBox.Text = anim.LabelColor;
        FooterColorBox.Text = anim.FooterColor;

        HudColorBox.Text = anim.HudBackgroundColor;
        HudOpacitySlider.Value = Math.Clamp(anim.HudOpacity, 0.05, 1);
        HudStyleCombo.SelectedItem = HudStyleEntryFor(anim.HudStyle);
        HudAlignmentCombo.SelectedItem = HudAlignmentEntryFor(anim.HudAlignment);

        var combo = anim.ComboHud ??= new ComboHudSettings();
        ComboHudCheck.IsChecked = combo.Enabled;
        ComboSizeSlider.Value = Math.Clamp(combo.Size, ComboHudSettings.MinSize, ComboHudSettings.MaxSize);
        ComboOpacitySlider.Value = Math.Clamp(combo.Opacity, ComboHudSettings.MinOpacity, ComboHudSettings.MaxOpacity);

        ComboNumberAnimCombo.SelectedItem = ComboAnimEntryFor(ComboNumberAnimCombo, combo.Number.Style);
        ComboNumberIntensitySlider.Value = Math.Clamp(combo.Number.Intensity, ComboPartSettings.MinIntensity, ComboPartSettings.MaxIntensity);
        ComboNumberColorBox.Text = combo.Number.Color ?? combo.Color;

        ComboStatsAnimCombo.SelectedItem = ComboAnimEntryFor(ComboStatsAnimCombo, combo.Stats.Style);
        ComboStatsIntensitySlider.Value = Math.Clamp(combo.Stats.Intensity, ComboPartSettings.MinIntensity, ComboPartSettings.MaxIntensity);
        ComboStatsColorBox.Text = combo.Stats.Color ?? "";

        ComboMissAnimCombo.SelectedItem = ComboAnimEntryFor(ComboMissAnimCombo, combo.Miss.Style);
        ComboMissIntensitySlider.Value = Math.Clamp(combo.Miss.Intensity, ComboPartSettings.MinIntensity, ComboPartSettings.MaxIntensity);
        ComboMissColorBox.Text = combo.Miss.Color ?? "";

        ComboPathBox.Text = _overlay.ComboBridgePath;

        // Aviso de hitos: estado, imágenes y aspecto guardados en el perfil.
        var toast = combo.Toast ??= new ComboToastSettings();
        ToastCheck.IsChecked = toast.Enabled;
        ToastWidthSlider.Value = Math.Clamp(toast.Width, ComboToastSettings.MinWidth, ComboToastSettings.MaxWidth);
        ToastDurationSlider.Value = Math.Clamp(toast.Duration, ComboToastSettings.MinSeconds, ComboToastSettings.MaxSeconds);
        ToastOpacitySlider.Value = Math.Clamp(toast.Opacity, ComboToastSettings.MinOpacity, ComboToastSettings.MaxOpacity);
        ToastRandomCheck.IsChecked = toast.RandomImage;
        RebuildToastRepeatCombo();
        ToastList.Items.Clear();
        foreach (string path in toast.Images) ToastList.Items.Add(new ToastEntry(path));
        UpdateToastCount();

        UpdateComboState();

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
        NoteBandLabel.Text = Loc.F(
            NoteBandAutoCheck.IsChecked == true ? "Lbl_NoteBandHeightAuto" : "Lbl_NoteBandHeight",
            NoteBandSlider.Value.ToString("0"));

        // Valor actual junto a cada etiqueta para no tener que abrir nada más.
        OpacityLabel.Text = $"{Loc.T("Lbl_Opacity")}: {OpacitySlider.Value * 100:0} %";
        RadiusLabel.Text = $"{Loc.T("Lbl_CornerRadius")}: {RadiusSlider.Value:0} px";
        GlowLabel.Text = $"{Loc.T("Lbl_Glow")}: {GlowSlider.Value:0.##}";

        PulseDecayLabel.Text = $"{Loc.T("Lbl_PulseDecay")}: {PulseDecaySlider.Value:0.00}";
        PopAmountLabel.Text = $"{Loc.T("Lbl_PopAmount")}: {PopAmountSlider.Value:0.00}";
        RippleLabel.Text = $"{Loc.T("Lbl_Ripple")}: {RippleSlider.Value:0.00}";
        LaneSpeedLabel.Text = $"{Loc.T("Lbl_LaneSpeed")}: {LaneSpeedSlider.Value:0}";
        LaneScrollLabel.Text = $"{Loc.T("Lbl_LaneScroll")}: {LaneScrollSlider.Value:0}";
        LaneHeightLabel.Text = $"{Loc.T("Lbl_LaneHeight")}: {LaneHeightSlider.Value:0}";
        LaneFadeLabel.Text = $"{Loc.T("Lbl_LaneFade")}: {LaneFadeSlider.Value:0.00}";
        NeonDurationLabel.Text = $"{Loc.T("Lbl_NeonDuration")}: {NeonDurationSlider.Value:0.00}";
        NeonScaleLabel.Text = $"{Loc.T("Lbl_NeonScale")}: {NeonScaleSlider.Value:0.00}";
        ShakeAmountLabel.Text = $"{Loc.T("Lbl_ShakeAmount")}: {ShakeAmountSlider.Value:0.0}";
        ShakeFreqLabel.Text = $"{Loc.T("Lbl_ShakeFreq")}: {ShakeFrequencySlider.Value:0}";
        FillRiseLabel.Text = $"{Loc.T("Lbl_FillRise")}: {FillRiseSlider.Value:0.00}";
        FillFadeLabel.Text = $"{Loc.T("Lbl_FillFade")}: {FillFadeSlider.Value:0.00}";
        FlashDecayLabel.Text = $"{Loc.T("Lbl_FlashDecay")}: {FlashDecaySlider.Value:0.00}";
        FlashStrengthLabel.Text = $"{Loc.T("Lbl_FlashStrength")}: {FlashStrengthSlider.Value:0.00}";
        SweepDurationLabel.Text = $"{Loc.T("Lbl_SweepDuration")}: {SweepDurationSlider.Value:0.00}";
        SweepWidthLabel.Text = $"{Loc.T("Lbl_SweepWidth")}: {SweepWidthSlider.Value:0.00}";
        HeartbeatPeriodLabel.Text = $"{Loc.T("Lbl_HeartbeatPeriod")}: {HeartbeatPeriodSlider.Value:0.00}";
        HeartbeatStrengthLabel.Text = $"{Loc.T("Lbl_HeartbeatStrength")}: {HeartbeatStrengthSlider.Value:0.00}";
        LabelFontLabel.Text = $"{Loc.T("Lbl_LabelFont")}: {LabelFontSlider.Value:0}";
        FooterFontLabel.Text = $"{Loc.T("Lbl_FooterFont")}: {FooterFontSlider.Value:0}";
        NoteSpeedLabel.Text = $"{Loc.T("Lbl_NoteSpeed")}: {NoteSpeedSlider.Value:0}";
        NoteSizeLabel.Text = $"{Loc.T("Lbl_NoteSize")}: {NoteSizeSlider.Value:0}";
        NoteOpacityLabel.Text = $"{Loc.T("Lbl_NoteOpacity")}: {NoteOpacitySlider.Value * 100:0} %";
        HudOpacityLabel.Text = $"{Loc.T("Lbl_HudOpacity")}: {HudOpacitySlider.Value * 100:0} %";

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
                NotesCheck, NoteStyleCombo, NoteDirectionCombo,
                NoteSpeedSlider, NoteSizeSlider, NoteOpacitySlider,
                NoteBandSlider, NoteBandAutoCheck,
                LabelsCheck, CountersCheck, KpsCheck, TotalCheck, PeakCheck,
                LabelFontSlider, FooterFontSlider, LabelColorBox, FooterColorBox,
                LabelFontCombo, FooterFontCombo, LabelBoldCheck, LabelItalicCheck,
                FooterBoldCheck, FooterItalicCheck, ComboFontCombo,
                HudFontCombo, HudBoldCheck, HudItalicCheck,
                ComboFontBoldCheck, ComboFontItalicCheck,
                HudColorBox, HudOpacitySlider, HudStyleCombo, HudAlignmentCombo,
                ChromaColorBox, MouseCheck,
                ComboHudCheck, ComboSizeSlider, ComboOpacitySlider,
                ComboNumberAnimCombo, ComboNumberIntensitySlider, ComboNumberColorBox,
                ComboStatsAnimCombo, ComboStatsIntensitySlider, ComboStatsColorBox,
                ComboMissAnimCombo, ComboMissIntensitySlider, ComboMissColorBox))
            return;

        var anim = _working.Animation;

        if (ModeCombo.SelectedItem is AnimationModeEntry modeEntry)
        {
            anim.Mode = modeEntry.Mode;
            if (_shownMode != anim.Mode) SyncModePanels(anim.Mode);
        }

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

        anim.ShowNotes = NotesCheck.IsChecked == true;
        if (NoteStyleCombo.SelectedItem is NoteStyleEntry styleEntry)
            anim.NoteStyle = styleEntry.Style;
        if (NoteDirectionCombo.SelectedItem is NoteDirectionEntry directionEntry)
            anim.NoteDirection = directionEntry.Direction;
        anim.NoteSpeed = NoteSpeedSlider.Value;
        anim.NoteSize = NoteSizeSlider.Value;
        anim.NoteOpacity = NoteOpacitySlider.Value;

        if (NoteBandAutoCheck.IsChecked == true)
        {
            anim.NoteBandHeight = 0;
            double autoHeight = NoteField.AutoBandHeight(anim);
            if (Math.Abs(NoteBandSlider.Value - autoHeight) > 0.01)
            {
                bool wasSuppressed = _suppressEvents;
                _suppressEvents = true;
                NoteBandSlider.Value = Math.Clamp(autoHeight, NoteBandSlider.Minimum, NoteBandSlider.Maximum);
                _suppressEvents = wasSuppressed;
            }
        }
        else
        {
            anim.NoteBandHeight = Math.Clamp(NoteBandSlider.Value, NoteField.MinManualBand, NoteField.MaxManualBand);
        }

        UpdateDerivedLabels();

        anim.ShowLabels = LabelsCheck.IsChecked == true;
        anim.ShowCounters = CountersCheck.IsChecked == true;
        anim.ShowKps = KpsCheck.IsChecked == true;
        anim.ShowTotal = TotalCheck.IsChecked == true;
        anim.ShowPeak = PeakCheck.IsChecked == true;

        anim.LabelFontSize = LabelFontSlider.Value;
        anim.FooterFontSize = FooterFontSlider.Value;
        anim.LabelFontFamily = SelectedFont(LabelFontCombo);
        anim.FooterFontFamily = SelectedFont(FooterFontCombo);
        anim.LabelFontBold = LabelBoldCheck.IsChecked == true;
        anim.LabelFontItalic = LabelItalicCheck.IsChecked == true;
        anim.FooterFontBold = FooterBoldCheck.IsChecked == true;
        anim.FooterFontItalic = FooterItalicCheck.IsChecked == true;
        if (Rgba.TryParse(LabelColorBox.Text, out _)) anim.LabelColor = LabelColorBox.Text.Trim();
        if (Rgba.TryParse(FooterColorBox.Text, out _)) anim.FooterColor = FooterColorBox.Text.Trim();

        if (Rgba.TryParse(HudColorBox.Text, out _)) anim.HudBackgroundColor = HudColorBox.Text.Trim();
        anim.HudOpacity = HudOpacitySlider.Value;
        if (HudStyleCombo.SelectedItem is HudStyleEntry hudStyleEntry)
            anim.HudStyle = hudStyleEntry.Style;
        if (HudAlignmentCombo.SelectedItem is HudAlignmentEntry hudAlignmentEntry)
            anim.HudAlignment = hudAlignmentEntry.Alignment;
        anim.HudFontFamily = SelectedFont(HudFontCombo);
        anim.HudFontBold = HudBoldCheck.IsChecked == true;
        anim.HudFontItalic = HudItalicCheck.IsChecked == true;

        if (Rgba.TryParse(ChromaColorBox.Text, out _)) anim.ChromaKeyColor = ChromaColorBox.Text.Trim();

        _working.CaptureMouseButtons = MouseCheck.IsChecked == true;

        var combo = anim.ComboHud ??= new ComboHudSettings();
        combo.Enabled = ComboHudCheck.IsChecked == true;
        combo.Size = Math.Clamp(ComboSizeSlider.Value, ComboHudSettings.MinSize, ComboHudSettings.MaxSize);
        combo.Opacity = Math.Clamp(ComboOpacitySlider.Value, ComboHudSettings.MinOpacity, ComboHudSettings.MaxOpacity);
        combo.FontFamily = SelectedFont(ComboFontCombo);
        combo.FontBold = ComboFontBoldCheck.IsChecked == true;
        combo.FontItalic = ComboFontItalicCheck.IsChecked == true;

        // El color del número es el principal: si el usuario lo cambia, las partes
        // que heredan lo siguen. Las cajas vacías significan «heredar».
        string numberColor = string.IsNullOrWhiteSpace(ComboNumberColorBox.Text)
            ? combo.Color
            : ComboNumberColorBox.Text.Trim();
        if (Rgba.TryParse(numberColor, out _)) combo.Color = numberColor;

        ReadComboPart(ComboNumberAnimCombo, ComboNumberIntensitySlider, ComboNumberColorBox, combo.Number, combo.Color);
        ReadComboPart(ComboStatsAnimCombo, ComboStatsIntensitySlider, ComboStatsColorBox, combo.Stats, null);
        ReadComboPart(ComboMissAnimCombo, ComboMissIntensitySlider, ComboMissColorBox, combo.Miss, null);

        ApplyLive();
        UpdateComboIntensityState();
    }

    /// <summary>
    /// Copia una parte del HUD desde sus controles. <paramref name="inheritColor"/>
    /// null significa que la caja vacía se guarda como «heredar»; si trae color,
    /// ese es el valor válido al que vuelve una caja ilegible.
    /// </summary>
    private static void ReadComboPart(ComboBox animCombo, Slider intensity, TextBox colorBox,
        ComboPartSettings part, string? inheritColor)
    {
        if (animCombo.SelectedItem is ComboAnimEntry entry) part.Style = entry.Style;
        part.Intensity = Math.Clamp(intensity.Value, ComboPartSettings.MinIntensity, ComboPartSettings.MaxIntensity);

        string text = colorBox.Text.Trim();
        if (text.Length == 0)
            part.Color = inheritColor;
        else if (Rgba.TryParse(text, out _))
            part.Color = text;
    }

    // ------------------------------------------------------------ aviso de hitos (toast)

    /// <summary>Entrada de la lista: archivo suelto o carpeta con imágenes.</summary>
    private sealed class ToastEntry
    {
        public ToastEntry(string path)
        {
            Path = path;
            IsFolder = Directory.Exists(path);
            Display = IsFolder ? System.IO.Path.GetFileName(path.TrimEnd('\\', '/')) : System.IO.Path.GetFileName(path);
            if (string.IsNullOrWhiteSpace(Display)) Display = path;
            Kind = IsFolder ? Loc.T("Toast_KindFolder") : Loc.T("Toast_KindFile");
            Thumbnail = LoadThumbnail(path);
        }

        public string Path { get; }
        public bool IsFolder { get; }
        public string Display { get; }
        public string Kind { get; }
        public System.Windows.Media.Imaging.BitmapSource? Thumbnail { get; }

        public override string ToString() => Display;

        /// <summary>
        /// Miniatura barata: se decodifica a 64 px de ancho con la imagen encogida
        /// por el propio decodificador. En carpetas se usa la primera imagen que haya.
        /// </summary>
        private static System.Windows.Media.Imaging.BitmapSource? LoadThumbnail(string path)
        {
            string? file = path;

            try
            {
                if (Directory.Exists(path))
                {
                    file = Directory.EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly)
                        .Where(f => Types.Contains(System.IO.Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault();
                }

                if (file is null || !File.Exists(file)) return null;

                var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreImageCache;
                bitmap.DecodePixelWidth = 64;
                bitmap.UriSource = new Uri(file, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                           or FileFormatException
                                           or System.Security.SecurityException)
            {
                return null;
            }
        }

        internal static readonly string[] Types = { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };
    }

    /// <summary>
    /// Acepta los archivos que se arrastran a la ventana: imágenes sueltas o
    /// carpetas (de las que luego se leen las imágenes que contengan).
    /// </summary>
    private static List<string> AcceptedPaths(System.Windows.IDataObject? data)
    {
        var result = new List<string>();
        if (data is null || !data.GetDataPresent(DataFormats.FileDrop)) return result;

        if (data.GetData(DataFormats.FileDrop) is not string[] paths) return result;

        foreach (string path in paths)
        {
            if (Directory.Exists(path))
            {
                result.Add(path);
            }
            else if (File.Exists(path))
            {
                string extension = System.IO.Path.GetExtension(path);
                if (ToastEntry.Types.Contains(extension, StringComparer.OrdinalIgnoreCase))
                    result.Add(path);
            }
        }

        return result;
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = AcceptedPaths(e.Data).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        var paths = AcceptedPaths(e.Data);
        if (paths.Count == 0)
        {
            e.Handled = true;
            return;
        }

        // Soltar fuera de la zona también añade: la ventana entera es un destino.
        AddToastPaths(paths);
        ToastDropZone.Background = new SolidColorBrush(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF));
        Tabs.SelectedIndex = (int)SettingsTab.Combo;
        e.Handled = true;
    }

    private void ToastDropZone_DragOver(object sender, DragEventArgs e)
    {
        bool ok = AcceptedPaths(e.Data).Count > 0;
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        ToastDropZone.Background = new SolidColorBrush(Color.FromArgb(ok ? (byte)0x22 : (byte)0x0A, 0xFF, 0x53, 0xD8));
        e.Handled = true;
    }

    private void ToastDropZone_DragLeave(object sender, DragEventArgs e)
    {
        ToastDropZone.Background = new SolidColorBrush(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF));
        e.Handled = true;
    }

    private void ToastDropZone_Drop(object sender, DragEventArgs e)
    {
        ToastDropZone.Background = new SolidColorBrush(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF));

        var paths = AcceptedPaths(e.Data);
        if (paths.Count == 0)
        {
            e.Handled = true;
            return;
        }

        AddToastPaths(paths);
        e.Handled = true;
    }

    /// <summary>Añade rutas a la lista sin duplicar (la búsqueda no distingue mayúsculas).</summary>
    private void AddToastPaths(IEnumerable<string> paths)
    {
        if (!CanApplyWith(ToastList)) return;

        var existing = ToastList.Items.OfType<ToastEntry>()
            .Select(entry => entry.Path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        int added = 0;
        foreach (string raw in paths)
        {
            string path;
            try
            {
                path = System.IO.Path.GetFullPath(Environment.ExpandEnvironmentVariables(raw.Trim()));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (!existing.Add(path)) continue;

            ToastList.Items.Add(new ToastEntry(path));
            added++;
        }

        if (added == 0) return;

        _working.Animation.ComboHud ??= new ComboHudSettings();
        _working.Animation.ComboHud.Toast.Images = ToastList.Items.OfType<ToastEntry>()
            .Select(entry => entry.Path)
            .ToList();

        UpdateToastCount();
        Toast_Changed(this, new RoutedEventArgs());
    }

    private void ToastAddFiles_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApply) return;

        var dialog = new OpenFileDialog
        {
            Title = Loc.T("Toast_AddFilesTitle"),
            Filter = Loc.T("Toast_ImageFilter"),
            Multiselect = true
        };

        if (dialog.ShowDialog(this) == true) AddToastPaths(dialog.FileNames);
    }

    private void ToastAddFolder_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApply) return;

        var dialog = new OpenFolderDialog
        {
            Title = Loc.T("Toast_AddFolderTitle"),
            Multiselect = true
        };

        if (dialog.ShowDialog(this) == true) AddToastPaths(dialog.FolderNames);
    }

    private void ToastRemove_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(ToastList)) return;

        var selected = ToastList.SelectedItems.OfType<ToastEntry>().ToList();
        if (selected.Count == 0) return;

        foreach (var entry in selected) ToastList.Items.Remove(entry);

        _working.Animation.ComboHud ??= new ComboHudSettings();
        _working.Animation.ComboHud.Toast.Images = ToastList.Items.OfType<ToastEntry>()
            .Select(entry => entry.Path)
            .ToList();

        UpdateToastCount();
        Toast_Changed(this, new RoutedEventArgs());
    }

    private void ToastList_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Delete) return;

        ToastRemove_Click(sender, new RoutedEventArgs());
        e.Handled = true;
    }

    private void UpdateToastCount()
    {
        if (ToastCountLabel is null) return;

        int count = ToastList.Items.Count;
        ToastCountLabel.Text = count == 0
            ? Loc.T("Toast_CountEmpty")
            : Loc.F("Toast_Count", count);
    }

    /// <summary>Ancho, duración, opacidad, aleatorio y repetición del aviso.</summary>
    private void ReadToastSettings(ComboToastSettings toast)
    {
        toast.Enabled = ToastCheck.IsChecked == true;
        toast.Width = Math.Clamp(ToastWidthSlider.Value, ComboToastSettings.MinWidth, ComboToastSettings.MaxWidth);
        toast.Duration = Math.Clamp(ToastDurationSlider.Value, ComboToastSettings.MinSeconds, ComboToastSettings.MaxSeconds);
        toast.Opacity = Math.Clamp(ToastOpacitySlider.Value, ComboToastSettings.MinOpacity, ComboToastSettings.MaxOpacity);
        toast.RandomImage = ToastRandomCheck.IsChecked == true;

        if (ToastRepeatCombo.SelectedItem is ToastRepeatEntry repeat) toast.Repeat = repeat.Repeat;

        toast.Images = ToastList.Items.OfType<ToastEntry>().Select(entry => entry.Path).ToList();
    }

    private void Toast_Changed(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(ToastCheck, ToastWidthSlider, ToastDurationSlider,
                ToastOpacitySlider, ToastRandomCheck, ToastRepeatCombo, ToastList))
            return;

        _working.Animation.ComboHud ??= new ComboHudSettings();
        ReadToastSettings(_working.Animation.ComboHud.Toast);
        ApplyLive();
    }

    private void RebuildToastRepeatCombo()
    {
        if (ToastRepeatCombo is null) return;

        var previous = (ToastRepeatCombo.SelectedItem as ToastRepeatEntry)?.Repeat
            ?? _working.Animation.ComboHud?.Toast.Repeat
            ?? ComboToastRepeat.PerSong;

        ToastRepeatCombo.Items.Clear();
        foreach (var repeat in Enum.GetValues<ComboToastRepeat>())
            ToastRepeatCombo.Items.Add(new ToastRepeatEntry(repeat));

        foreach (ToastRepeatEntry entry in ToastRepeatCombo.Items)
        {
            if (entry.Repeat != previous) continue;
            ToastRepeatCombo.SelectedItem = entry;
            break;
        }
    }

    private sealed record ToastRepeatEntry(ComboToastRepeat Repeat)
    {
        public override string ToString() => Loc.T("ToastRepeat_" + Repeat);
    }

    // ------------------------------------------------------------ combo (FNF)

    /// <summary>La casilla del HUD cambia con la misma ruta que el resto del estilo.</summary>
    private void Combo_Changed(object sender, RoutedEventArgs e) => Visual_Changed(sender, e);

    /// <summary>
    /// La ruta del puente no forma parte del perfil: se guarda como preferencia de
    /// aplicación, igual que el idioma, al salir del campo o pulsar Enter.
    /// </summary>
    private void ComboPath_Commit(object sender, RoutedEventArgs e) => CommitComboPath();

    private void ComboPath_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;

        e.Handled = true;
        CommitComboPath();
    }

    /// <summary>Solo marca el texto como pendiente: la ruta se aplica al confirmar.</summary>
    private void Combo_Dirty(object sender, TextChangedEventArgs e)
    {
        if (!CanApplyWith(ComboPathBox)) return;

        ComboPathBox.Background = _dirtyPathBrush;
    }

    private void CommitComboPath()
    {
        if (!CanApplyWith(ComboPathBox)) return;

        string text = ComboPathBox.Text.Trim();
        string resolved = ComboBridgeFile.ResolvePath(text);

        if (text.Length > 0 && !IsAcceptablePath(text, resolved))
            MessageBox.Show(Loc.T("Combo_InvalidPath"), Loc.T("Product_Name"));

        _overlay.ApplyComboBridgePath(text.Length == 0 ? null : text);

        bool wasSuppressed = _suppressEvents;
        _suppressEvents = true;
        ComboPathBox.Text = resolved;
        ComboPathBox.Background = Brushes.Transparent;
        _suppressEvents = wasSuppressed;

        UpdateComboState();
    }

    private static bool IsAcceptablePath(string text, string resolved)
    {
        string normalized = text.Trim();
        return !string.IsNullOrEmpty(resolved) &&
               (normalized.Contains('\\') || normalized.Contains('/') ||
                normalized.Equals(resolved, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Abre el selector de juegos: instala el adaptador y activa el HUD.</summary>
    private void ComboDetect_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(ComboPathBox, ComboHudCheck)) return;

        var picker = new FnfGamePickerWindow { Owner = this };
        if (picker.ShowDialog() != true || picker.Result is not { Ok: true } result) return;

        _overlay.ApplyComboBridgePath(result.BridgePath);
        if (picker.ChosenGame is { } chosen) _overlay.RememberComboGame(chosen.ExecutablePath, chosen.Engine);

        bool wasSuppressed = _suppressEvents;
        _suppressEvents = true;
        ComboPathBox.Text = _overlay.ComboBridgePath;
        ComboPathBox.Background = Brushes.Transparent;
        ComboHudCheck.IsChecked = true;
        _suppressEvents = wasSuppressed;

        CommitComboHudEnabled();
        UpdateComboState();

        MessageBox.Show(
            Loc.F("Combo_Installed", string.Join("\n", result.Files)),
            Loc.T("Product_Name"),
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    /// <summary>Elige a mano el archivo JSON del puente.</summary>
    private void ComboBrowse_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(ComboPathBox)) return;

        var dialog = new SaveFileDialog
        {
            Title = Loc.T("Lbl_ComboBridgeFile"),
            FileName = ComboBridgeFile.FileName,
            Filter = "JSON (*.json)|*.json|Todos los archivos|*.*",
            InitialDirectory = System.IO.Path.GetDirectoryName(_overlay.ComboBridgePath) ?? ""
        };

        if (dialog.ShowDialog(this) != true) return;

        _overlay.ApplyComboBridgePath(dialog.FileName);

        bool wasSuppressed = _suppressEvents;
        _suppressEvents = true;
        ComboPathBox.Text = _overlay.ComboBridgePath;
        ComboPathBox.Background = Brushes.Transparent;
        _suppressEvents = wasSuppressed;

        UpdateComboState();
    }

    private void ComboResetPath_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(ComboPathBox)) return;

        _overlay.ApplyComboBridgePath(null);

        bool wasSuppressed = _suppressEvents;
        _suppressEvents = true;
        ComboPathBox.Text = _overlay.ComboBridgePath;
        ComboPathBox.Background = Brushes.Transparent;
        _suppressEvents = wasSuppressed;

        UpdateComboState();
        MessageBox.Show(Loc.T("Combo_ResetPath"), Loc.T("Product_Name"));
    }

    /// <summary>
    /// Reescribe lo que falte en el juego donde se instaló el adaptador (por
    /// ejemplo, tras actualizar el mod, que se lleva el bloque de global.hx).
    /// No cambia la ruta del puente ni la casilla del HUD.
    /// </summary>
    private void ComboRepair_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(ComboPathBox)) return;

        var game = _overlay.LastComboGame;
        if (game is null)
        {
            MessageBox.Show(
                Loc.T("Combo_RepairNoGame"),
                Loc.T("Product_Name"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var result = FnfGameInstaller.Install(game, repair: true);

        if (!result.Ok)
        {
            MessageBox.Show(
                result.Error,
                Loc.T("Product_Name"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        _overlay.RememberComboGame(game.ExecutablePath, game.Engine);
        UpdateComboState();

        MessageBox.Show(
            result.Files.Count == 0
                ? Loc.T("Combo_RepairComplete")
                : Loc.F("Combo_Repaired", string.Join("\n", result.Files)),
            Loc.T("Product_Name"),
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    /// <summary>Activa o desactiva el HUD y lo aplica al overlay al instante.</summary>
    private void CommitComboHudEnabled()
    {
        var anim = _working.Animation;
        var combo = anim.ComboHud ??= new ComboHudSettings();
        combo.Enabled = ComboHudCheck.IsChecked == true;

        ApplyLive();
        UpdateComboState();
    }

    /// <summary>Texto de estado del puente, refrescado por un temporizador.</summary>
    private void UpdateComboState()
    {
        if (!_ready || ComboStateLabel is null || _overlay is null) return;

        var anim = _working.Animation;
        if (anim.ComboHud?.Enabled != true)
        {
            ComboStateLabel.Text = Loc.T("Combo_StateOff");
            return;
        }

        var tracker = _overlay.ComboTracker;
        if (!tracker.HasData)
        {
            ComboStateLabel.Text = Loc.T("Combo_StateIdle");
            return;
        }

        if (!_overlay.IsComboBridgeActive)
        {
            ComboStateLabel.Text = Loc.T("Combo_StateWaiting");
            return;
        }

        string engine = tracker.Engine.Length == 0 ? "?" : tracker.Engine;
        ComboStateLabel.Text = Loc.F(
            "Combo_StateActive",
            engine,
            tracker.Combo.ToString(),
            tracker.Misses.ToString());
    }

    private void ComboStateTimer_Tick(object? sender, EventArgs e) => UpdateComboState();

    private void NoteBandAuto_Changed(object sender, RoutedEventArgs e)
    {
        if (!CanApplyWith(NoteBandAutoCheck, NoteBandSlider, NoteSpeedSlider)) return;

        var anim = _working.Animation;
        bool auto = NoteBandAutoCheck.IsChecked == true;
        NoteBandSlider.IsEnabled = !auto;

        if (auto)
        {
            anim.NoteSpeed = NoteSpeedSlider.Value;
            anim.NoteBandHeight = 0;
            bool wasSuppressed = _suppressEvents;
            _suppressEvents = true;
            NoteBandSlider.Value = Math.Clamp(NoteField.AutoBandHeight(anim), NoteBandSlider.Minimum, NoteBandSlider.Maximum);
            _suppressEvents = wasSuppressed;
        }
        else
        {
            // Al pasar a manual se parte de la altura automática que se veía.
            anim.NoteBandHeight = Math.Clamp(NoteBandSlider.Value, NoteField.MinManualBand, NoteField.MaxManualBand);
        }

        UpdateDerivedLabels();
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
            BorderThicknessSlider.Value = Math.Clamp(
                double.IsFinite(_selectedKey.BorderThickness) ? _selectedKey.BorderThickness : 1.5, 0, 12);
            BorderAnimCombo.SelectedItem = BorderAnimEntryFor(_selectedKey.BorderAnimation);
            ShowBorderColor();
        }
        else
        {
            SelectedKeyLabel.Text = Loc.T("Lbl_SelectKey");
        }

        _suppressEvents = false;
    }

    /// <summary>Color efectivo del marco: el elegido o, si está vacío, el derivado de la tecla.</summary>
    private static Rgba EffectiveBorderColor(KeyBinding key) =>
        Rgba.Parse(key.BorderColor, Rgba.Parse(key.Color, Rgba.White).Scale(0.55f));

    /// <summary>Refleja en la caja hexa el color del marco (fijo o automático).</summary>
    private void ShowBorderColor()
    {
        if (_selectedKey is null) return;

        bool previous = _suppressEvents;
        _suppressEvents = true;
        BorderColorBox.Text = EffectiveBorderColor(_selectedKey).ToString();
        BorderColorBox.BorderBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x36, 0x44));
        _suppressEvents = previous;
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

    private void BorderThickness_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || _selectedKey is null) return;

        _selectedKey.BorderThickness = BorderThicknessSlider.Value;
        ApplyLive();
    }

    private void BorderColorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!CanApplyWith(BorderColorBox)) return;

        bool valid = Rgba.TryParse(BorderColorBox.Text, out _);
        BorderColorBox.BorderBrush = valid
            ? new SolidColorBrush(Color.FromRgb(0x2E, 0x36, 0x44))
            : Brushes.IndianRed;

        if (!valid || _selectedKey is null) return;

        _selectedKey.BorderColor = BorderColorBox.Text.Trim();
        ApplyLive();
    }

    private void BorderColorAuto_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApply || _selectedKey is null) return;

        _selectedKey.BorderColor = "";
        ShowBorderColor();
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
        if (string.IsNullOrWhiteSpace(_selectedKey.BorderColor)) ShowBorderColor();
        RefreshSelectedSummary();
        ApplyLive();
    }

    /// <summary>
    /// Abre la rueda de color para el campo «…» que se pulsó. El diálogo aplica el
    /// color en vivo (por eso se ve al instante en el overlay) y devuelve el valor
    /// original si se cancela.
    /// </summary>
    private void ColorPicker_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApply) return;
        if (sender is not Button { Tag: string target }) return;

        var anim = _working.Animation;

        TextBox box;
        Rgba current;
        Action<string> apply;
        bool borderWasAuto = false;

        switch (target)
        {
            case "label":
                box = LabelColorBox;
                current = Rgba.Parse(box.Text, Rgba.White);
                apply = text => anim.LabelColor = text;
                break;

            case "footer":
                box = FooterColorBox;
                current = Rgba.Parse(box.Text, Rgba.White);
                apply = text => anim.FooterColor = text;
                break;

            case "hud":
                box = HudColorBox;
                current = Rgba.Parse(box.Text, Rgba.Black);
                apply = text => anim.HudBackgroundColor = text;
                break;

            case "chroma":
                box = ChromaColorBox;
                current = Rgba.Parse(box.Text, Rgba.Black);
                apply = text => anim.ChromaKeyColor = text;
                break;

            case "combo-number":
            case "combo-stats":
            case "combo-miss":
            {
                var combo = anim.ComboHud ??= new ComboHudSettings();
                ComboPartSettings part = target switch
                {
                    "combo-number" => combo.Number,
                    "combo-stats" => combo.Stats,
                    _ => combo.Miss
                };

                box = target switch
                {
                    "combo-number" => ComboNumberColorBox,
                    "combo-stats" => ComboStatsColorBox,
                    _ => ComboMissColorBox
                };

                // Vacío = heredar del número: el selector arranca en ese color.
                current = Rgba.Parse(string.IsNullOrWhiteSpace(part.Color) ? combo.Color : part.Color,
                    Rgba.Parse(combo.Color, Rgba.White));
                apply = text => part.Color = text;
                break;
            }

            case "key":
                if (_selectedKey is null) return;
                box = ColorBox;
                current = Rgba.Parse(box.Text, Rgba.White);
                apply = text =>
                {
                    if (_selectedKey is not null) _selectedKey.Color = text;
                };
                break;

            case "border":
                if (_selectedKey is null) return;
                box = BorderColorBox;
                current = EffectiveBorderColor(_selectedKey);
                borderWasAuto = string.IsNullOrWhiteSpace(_selectedKey.BorderColor);
                apply = text =>
                {
                    if (_selectedKey is not null) _selectedKey.BorderColor = text;
                };
                break;

            default:
                return;
        }

        var picker = new ColorPickerWindow(current, color =>
        {
            string text = color.ToString();

            _suppressEvents = true;
            box.Text = text;
            _suppressEvents = false;

            apply(text);

            if (target == "key") RefreshSelectedSummary();

            ApplyLive();
        })
        {
            Owner = this
        };

        picker.ShowDialog();

        if (target == "border" && borderWasAuto && picker.DialogResult != true && _selectedKey is not null)
        {
            // Cancelar un marco automático lo deja otra vez en automático en vez de
            // fijarlo al color derivado que se usó como valor inicial de la rueda.
            _selectedKey.BorderColor = "";
            ShowBorderColor();
            ApplyLive();
        }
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

    /// <summary>
    /// Copia el tamaño y el color del marco de la tecla seleccionada al resto,
    /// previa confirmación: para elegir otro marco basta con seleccionar otra tecla.
    /// </summary>
    private void BorderToAll_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApply || _selectedKey is null) return;

        int others = _working.Keys.Count - 1;
        if (others <= 0) return;

        double thickness = double.IsFinite(_selectedKey.BorderThickness) ? _selectedKey.BorderThickness : 1.5;
        string color = string.IsNullOrWhiteSpace(_selectedKey.BorderColor)
            ? Loc.T("Btn_Auto")
            : EffectiveBorderColor(_selectedKey).ToString();
        BorderAnimationMode animation = Enum.IsDefined(_selectedKey.BorderAnimation)
            ? _selectedKey.BorderAnimation
            : BorderAnimationMode.Auto;

        var answer = MessageBox.Show(
            Loc.F("Msg_ApplyBorderAll", _selectedKey.DisplayLabel, thickness.ToString("0.##"), color,
                Loc.T("BorderAnim_" + animation), others),
            Loc.T("Product_Name"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes) return;

        foreach (var key in _working.Keys)
        {
            key.BorderThickness = thickness;
            key.BorderColor = _selectedKey.BorderColor;
            key.BorderAnimation = animation;
        }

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

    /// <summary>Entrada de «Animación del marco»: etiqueta traducida según el idioma activo.</summary>
    private sealed record BorderAnimationEntry(BorderAnimationMode Mode)
    {
        public override string ToString() => Loc.T("BorderAnim_" + Mode);
    }

    private BorderAnimationEntry? BorderAnimEntryFor(BorderAnimationMode mode)
    {
        foreach (BorderAnimationEntry entry in BorderAnimCombo.Items)
            if (entry.Mode == mode) return entry;

        return null;
    }

    /// <summary>Entrada del desplegable «Aspecto del HUD».</summary>
    private sealed record HudStyleEntry(HudStyle Style)
    {
        public override string ToString() => Loc.T("HudStyle_" + Style);
    }

    private HudStyleEntry? HudStyleEntryFor(HudStyle style)
    {
        foreach (HudStyleEntry entry in HudStyleCombo.Items)
            if (entry.Style == style) return entry;

        return null;
    }

    /// <summary>Entrada del desplegable «Alineación HUD».</summary>
    private sealed record HudAlignmentEntry(HudAlignment Alignment)
    {
        public override string ToString() => Loc.T("HudAlignment_" + Alignment);
    }

    private HudAlignmentEntry? HudAlignmentEntryFor(HudAlignment alignment)
    {
        foreach (HudAlignmentEntry entry in HudAlignmentCombo.Items)
            if (entry.Alignment == alignment) return entry;

        return null;
    }

    /// <summary>Entrada del desplegable «Estilo de la nota».</summary>
    private sealed record NoteStyleEntry(NoteStyle Style)
    {
        public override string ToString() => Loc.T("NoteStyle_" + Style);
    }

    private NoteStyleEntry? NoteStyleEntryFor(NoteStyle style)
    {
        foreach (NoteStyleEntry entry in NoteStyleCombo.Items)
            if (entry.Style == style) return entry;

        return null;
    }

    /// <summary>Entrada del desplegable «Dirección» de las notas.</summary>
    private sealed record NoteDirectionEntry(NoteScrollDirection Direction)
    {
        public override string ToString() => Loc.T("NoteDir_" + Direction);
    }

    private NoteDirectionEntry? NoteDirectionEntryFor(NoteScrollDirection direction)
    {
        foreach (NoteDirectionEntry entry in NoteDirectionCombo.Items)
            if (entry.Direction == direction) return entry;

        return null;
    }

    /// <summary>Entrada del desplegable de animación del HUD de combo.</summary>
    private sealed record ComboAnimEntry(ComboAnimationStyle Style)
    {
        public override string ToString() => Loc.T("ComboAnim_" + Style);
    }

    private ComboAnimEntry? ComboAnimEntryFor(ComboBox combo, ComboAnimationStyle style)
    {
        foreach (ComboAnimEntry entry in combo.Items)
            if (entry.Style == style) return entry;

        return null;
    }

    /// <summary>La intensidad solo se puede ajustar si el estilo anima algo.</summary>
    private void UpdateComboIntensityState()
    {
        if (ComboNumberIntensitySlider is null) return;

        var hud = _working.Animation.ComboHud;

        SetIntensityEnabled(ComboNumberAnimCombo, ComboNumberIntensitySlider, hud?.Number.Style);
        SetIntensityEnabled(ComboStatsAnimCombo, ComboStatsIntensitySlider, hud?.Stats.Style);
        SetIntensityEnabled(ComboMissAnimCombo, ComboMissIntensitySlider, hud?.Miss.Style);

        static void SetIntensityEnabled(ComboBox combo, Slider slider, ComboAnimationStyle? fallback)
        {
            ComboAnimationStyle style = (combo.SelectedItem as ComboAnimEntry)?.Style
                ?? fallback
                ?? ComboAnimationStyle.Pulse;

            slider.IsEnabled = style != ComboAnimationStyle.None;
        }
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
