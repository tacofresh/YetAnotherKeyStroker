using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KeyOverlay.App.Interop;
using KeyOverlay.App.Localization;
using KeyOverlay.App.Rendering;
using KeyOverlay.Core.Animation;
using KeyOverlay.Core.Bridge;
using KeyOverlay.Core.Input;
using KeyOverlay.Core.Models;
using KeyOverlay.Core.Stats;
using KeyOverlay.Core.Storage;
using KeyOverlay.Core.Updates;
using KeyBinding = KeyOverlay.Core.Models.KeyBinding;

namespace KeyOverlay.App;

/// <summary>Pestaña con la que se abre el panel de configuración.</summary>
public enum SettingsTab
{
    Visual = 0,
    Combo = 1,
    Size = 2,
    Keys = 3
}

/// <summary>
/// Ventana del overlay. Flujo de datos por frame:
/// hook (hilo propio) → cola SPSC → FrameClock (hilo propio) → tick en UI →
/// drenar cola, avanzar animadores, actualizar visuales.
/// </summary>
public partial class OverlayWindow : Window
{
    private const long MetricsRefreshTicks = 2; // el panel no necesita 240 Hz

    /// <summary>Cuánto se queda la banda de atajos en pantalla.</summary>
    private static readonly TimeSpan HotkeyHintDuration = TimeSpan.FromSeconds(4);

    private readonly InputEventQueue _queue = new();
    private readonly SessionMetrics _metrics = new() { KpsWindowTicks = Stopwatch.Frequency };
    private readonly FrameClock _frameClock;
    private readonly Dictionary<int, KeyAnimator> _animators = new();
    private readonly Dictionary<int, KeyVisual> _visuals = new();
    private readonly InputEvent[] _drainBuffer = new InputEvent[1024];
    private readonly NoteLayer _noteLayer;

    // Puente FNF: sondeo del archivo local dentro del bucle de frames.
    private static readonly long ComboBridgePollTicks = Stopwatch.Frequency / 20; // ~50 ms
    private readonly ComboBridgeTracker _comboTracker = new();
    private bool _comboBridgeEnabled;
    private string _comboBridgePath = ComboBridgeFile.DefaultPath;
    private DateTime _comboFileWriteUtc = DateTime.MinValue;
    private long _comboFileLength = -1;
    private long _nextComboPollTicks;

    // Widget de combo: animaciones propias, opacidad y arrastre en edición.
    private const double ComboHitAnimSeconds = 0.28;
    private const double ComboMissAnimSeconds = 0.6;
    private static readonly Color ComboMissColor = Color.FromRgb(0xFF, 0x4D, 0x5E);

    private readonly SolidColorBrush _comboValueBrush = new(Colors.White);
    private readonly SolidColorBrush _comboSecondaryBrush = new(Colors.White);
    private readonly SolidColorBrush _comboLabelBrush = new(Colors.White);
    private Rgba _comboBaseColor = Rgba.White;
    private Rgba _comboNumberColor = Rgba.White;
    private Rgba _comboStatsColor = Rgba.White;
    private Rgba _comboMissColor = Rgba.White;
    private ComboAnimationStyle _comboNumberStyle = ComboAnimationStyle.Pulse;
    private ComboAnimationStyle _comboStatsStyle = ComboAnimationStyle.Pulse;
    private ComboAnimationStyle _comboMissStyle = ComboAnimationStyle.Pulse;
    private double _comboNumberIntensity = ComboPartSettings.DefaultIntensity;
    private double _comboStatsIntensity = ComboPartSettings.DefaultIntensity;
    private double _comboMissIntensity = ComboPartSettings.DefaultIntensity;
    private double _comboOpacity = 1.0;
    private double _comboHitAnim;
    private double _comboMissAnim;
    private bool _comboDragging;
    private Point _comboDragStart;
    private double _comboDragOriginX;
    private double _comboDragOriginY;

    // Aviso de hito (toast): imagen configurable, entrada/salida animada y arrastre.
    private const double ToastInSeconds = 0.22;
    private const double ToastOutSeconds = 0.3;
    private readonly ToastImageStore _toastImages = new();
    private readonly ComboToastTracker _toastTracker = new();
    private readonly Random _toastRandom = new();
    private ComboToastSettings _toastSettings = new();
    private BitmapSource? _toastBitmap;
    private int _toastImageIndex = -1;
    private double _toastElapsed;
    private double _toastDuration = ComboToastSettings.DefaultSeconds;
    private bool _toastVisible;
    private double _toastAutoX = ComboToastSettings.AutoPosition;
    private double _toastAutoY = ComboToastSettings.AutoPosition;
    private double _toastHeight;
    private bool _toastDragging;
    private Point _toastDragStart;
    private double _toastDragOriginX;
    private double _toastDragOriginY;
    private readonly SolidColorBrush _toastTextBrush = new(Colors.White);

    // Alto reservado encima de las teclas por las notas hacia arriba: la ventana
    // se desplaza ese tanto hacia arriba para que las teclas no se muevan.
    private double _appliedTopBand;

    private readonly HotkeyMatcher _resetHotkey;
    private readonly HotkeyMatcher _editHotkey;
    private readonly HotkeyMatcher _settingsHotkey;
    private readonly HotkeyMatcher _exitHotkey;
    private readonly HotkeyMatcher _moveHotkey;
    private readonly HotkeyMatcher _clickThroughHotkey;

    private Win32InputHook? _hook;
    private ProfileStore? _store;
    private OverlayProfile _profile = FactoryPresets.Dfjk();
    private AppSettings _settings = new();

    private bool _editing;
    private bool _clickThrough = true;
    private DispatcherTimer? _hintTimer;

    // Última release más nueva detectada (o sondeada desde el menú). Se guarda
    // para no volver a consultar la API en cada apertura del menú.
    private ReleaseInfo? _pendingRelease;

    // El aviso de atajos se enseña una vez en el primer clic y otra al activar el
    // click-through; este flag evita repetirlo en cada clic de la sesión.
    private bool _firstClickHintShown;
    private KeyVisual? _dragTarget;
    private KeyBinding? _dragBinding;
    private Point _dragStart;
    private double _dragOriginX;
    private double _dragOriginY;
    private bool _dragging;
    private bool _dirty;
    private bool _gameModeMenuBuilt;
    private long _frameCounter;

    // Modo mover ventana: el overlay sale del click-through, sigue al cursor con
    // clic izquierdo mantenido y se fija con el botón de la barra.
    private bool _moving;
    private bool _moveDragging;
    private bool _moveWasClickThrough = true;
    private bool _moveWasEditing;
    private Point _moveGrabOffset;

    // Estado del hook en forma de datos (no de texto) para poder reescribir el
    // pie de estado cada vez que cambia el idioma.
    private bool _hookActive;
    private string? _hookErrorMessage;

    public OverlayWindow()
    {
        InitializeComponent();

        _noteLayer = new NoteLayer(NotesCanvas);

        // Brushes mutables del widget de combo: se recolorean por frame sin
        // reasignar Foreground.
        ComboValueText.Foreground = _comboValueBrush;
        ComboMaxText.Foreground = _comboSecondaryBrush;
        ComboMissCountText.Foreground = _comboSecondaryBrush;
        ComboAccText.Foreground = _comboSecondaryBrush;
        ComboMaxLabel.Foreground = _comboLabelBrush;
        ComboMissLabel.Foreground = _comboLabelBrush;
        ComboAccLabel.Foreground = _comboLabelBrush;
        ApplyComboHudStyle();

        _resetHotkey = new HotkeyMatcher("Ctrl+Alt+R");
        _editHotkey = new HotkeyMatcher("Ctrl+Alt+E");
        _settingsHotkey = new HotkeyMatcher("Ctrl+Alt+S");
        _exitHotkey = new HotkeyMatcher("Ctrl+Alt+Q");
        _moveHotkey = new HotkeyMatcher("Ctrl+Alt+M");
        _clickThroughHotkey = new HotkeyMatcher("Ctrl+Alt+C");

        _frameClock = new FrameClock(Dispatcher, OnFrame);

        // El menú se abre con clic IZQUIERDO (el derecho ya lo abre solo por ContextMenu).
        Root.MouseLeftButtonDown += Root_MouseLeftButtonDown;
        Root.MouseMove += Root_MouseMove;
        Root.MouseLeftButtonUp += Root_MouseLeftButtonUp;

        Loaded += OnLoaded;
        Closed += OnClosed;

        // El idioma puede cambiar desde el panel o desde este mismo menú: en ambos
        // casos hay textos escritos por código (pie de estado, modo) que no son
        // DynamicResource y hay que reescribir a mano.
        Loc.Changed += OnLanguageChanged;
        Closed += (_, _) => Loc.Changed -= OnLanguageChanged;
    }

    /// <summary>Se dispara cuando el usuario cambia el perfil desde el panel.</summary>
    public event Action<OverlayProfile>? ProfileChanged;

    /// <summary>El usuario quiere abrir el panel de configuración en una pestaña.</summary>
    public event Action<SettingsTab>? OpenSettingsRequested;

    /// <summary>El usuario quiere cerrar la aplicación.</summary>
    public event Action? ExitRequested;

    /// <summary>
    /// Si no es null, la próxima tecla física pulsada se envía aquí en vez de
    /// contarse. Lo usa el panel para el botón «Añadir tecla».
    /// </summary>
    public Action<int>? KeyCaptureSink { get; set; }

    public OverlayProfile Profile => _profile;

    public AppSettings Settings => _settings;

    /// <summary>True si el layout se tocó (arrastre o cambio de modo) desde el último guardado.</summary>
    public bool HasUnsavedChanges => _dirty;

    public override string ToString() => $"KeyOverlay({_profile.Name})";

    // ------------------------------------------------------------------- setup

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            _store = new ProfileStore();
            var settings = _store.LoadSettings();
            var active = _store.EnsureDefaultProfiles(settings, FactoryPresets.All());
            var profile = _store.Load(active) ?? FactoryPresets.Dfjk();

            _settings = settings;
            _clickThrough = settings.ClickThrough;

            // El idioma se aplica antes de mostrar nada para que el primer frame
            // ya salga en el idioma guardado.
            Loc.Initialize(Loc.Parse(settings.Language));

            ApplyWindowPosition(settings);
            SetProfile(profile, persist: false);
        }

        StartHook();

        _frameClock.TargetFps = _profile.Animation.ClampedFps;
        _frameClock.Start();

        NativeMethods.SetTopmost(this, true);
        SetClickThrough(_clickThrough);

        Focusable = false;

        // Una comprobación por sesión, en segundo plano: si GitHub no responde a
        // tiempo, el usuario no se entera y el programa sigue como si nada.
        CheckForUpdatesAsync(manual: false);
    }

    private void ApplyWindowPosition(AppSettings settings)
    {
        if (settings.WindowLeft is double left && settings.WindowTop is double top &&
            !double.IsNaN(left) && !double.IsNaN(top))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
    }

    private void StartHook()
    {
        try
        {
            _hook = new Win32InputHook(_queue, _profile.CaptureMouseButtons);
            _hook.Start();
            _hookActive = true;
            _hookErrorMessage = null;
        }
        catch (Exception ex)
        {
            _hookActive = false;
            _hookErrorMessage = ex.Message;
            MessageBox.Show(
                Loc.F("Msg_HookFailed", ex.Message),
                Loc.T("Product_Name"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        UpdateStatusText();
    }

    /// <summary>
    /// Reescribe el texto del pie de estado según el hook y el idioma actual.
    /// Se llama al arrancar, al cambiar de idioma y al alternar click-through.
    /// </summary>
    private void UpdateStatusText()
    {
        if (_hook is null)
            StatusText.Text = Loc.T("Status_Ready");
        else if (!_hookActive)
            StatusText.Text = Loc.F("Status_HookError", _hookErrorMessage ?? string.Empty);
        else if (_hook.MouseHookUnavailable)
            StatusText.Text = Loc.T("Status_HookNoMouse");
        else
            StatusText.Text = Loc.T("Status_HookActive");

        ClickThroughText.Text = _clickThrough
            ? Loc.T("Status_OverlayOn")
            : Loc.T("Status_OverlayOff");
    }

    /// <summary>Vuelve a escribir todo texto generado por código tras cambiar de idioma.</summary>
    private void OnLanguageChanged()
    {
        UpdateStatusText();
        ModeText.Text = _editing ? Loc.T("Mode_Edit") : Loc.T("Mode_Game");
        FileLabel.Text = _profile.Name;
        SyncLanguageMenu();

        // El encabezado de «Buscar actualizaciones» lo escribe el código cuando hay
        // versión nueva, así que deja de seguir al DynamicResource: se reescribe.
        UpdateMenuUpdateLabel();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _frameClock.Dispose();
        _hook?.ReleaseAllHeld();
        _hook?.Dispose();
        _hook = null;

        PersistState();
    }

    private void PersistState()
    {
        if (_store is null) return;

        _settings.ClickThrough = _clickThrough;
        _settings.MetricsVisible = MetricsPanelVisible;
        _settings.WindowLeft = Left;
        // La posición guardada es la «lógica» (sin la franja de notas de arriba):
        // así al reabrir se aplica la misma compensación y las teclas no se mueven.
        _settings.WindowTop = Top + _appliedTopBand;

        try
        {
            _store.SaveSettings(_settings);
            _store.Save(_profile);
            _dirty = false;
        }
        catch (IOException)
        {
            // Si el disco falla, la sesión sigue viva; simplemente no persiste.
        }
    }

    // ------------------------------------------------------------------ perfil

    /// <summary>Carga un perfil y reconstruye los visuales.</summary>
    public void SetProfile(OverlayProfile profile, bool persist = true)
    {
        // Antes de cambiar de layout hay que soltar las teclas que estén abajo,
        // o quedarían luces encendidas en teclas que ya no existen.
        _hook?.ReleaseAllHeld();

        _profile = profile;
        _settings.ActiveProfile = profile.Name;
        _metrics.Clear();
        _metrics.KpsWindowTicks = Stopwatch.Frequency;

        RebuildVisuals();

        _resetHotkey.Rebind(profile.ResetHotkey);
        _frameClock.TargetFps = profile.Animation.ClampedFps;
        FileLabel.Text = profile.Name;
        ApplyHudStyle();
        SyncComboBridge();
        ApplyComboHudStyle();
        RefreshCanvasSize();

        ProfileChanged?.Invoke(profile);

        if (persist) PersistState();
    }

    private void RebuildVisuals()
    {
        KeysCanvas.Children.Clear();
        _visuals.Clear();
        _animators.Clear();
        _noteLayer.Clear();

        double scale = _profile.ClampedScale;
        double padding = Math.Max(0, _profile.Padding);

        foreach (var binding in _profile.Keys)
        {
            var animator = new KeyAnimator(binding);
            var visual = new KeyVisual(binding, _profile.Animation, scale, padding);

            _animators[binding.VirtualKey] = animator;
            _visuals[binding.VirtualKey] = visual;
            KeysCanvas.Children.Add(visual);

            if (_editing) AttachDragHandlers(visual);
        }

        RefreshCanvasSize();
    }

    /// <summary>Alto reservado bajo el HUD para la barra de «mover ventana».</summary>
    private const double MoveBarReserve = 56;

    /// <summary>Ancho mínimo de un overlay sin teclas (la barra de mover mide ~370 px).</summary>
    private const double EmptyMinWidth = 380;

    private void RefreshCanvasSize()
    {
        bool hasKeys = _profile.Keys.Count > 0;

        double width = hasKeys ? Math.Max(1, _profile.ContentWidth) : 0;
        double height = hasKeys ? Math.Max(1, _profile.ContentHeight) : 0;

        KeysCanvas.Width = width;
        KeysCanvas.Height = height;
        KeysCanvas.Visibility = hasKeys ? Visibility.Visible : Visibility.Collapsed;

        // El widget de combo flota dentro de la ventana en (X, Y) relativos a la
        // raíz: si está activado, la ventana crece lo necesario para que no se
        // recorte. Se mide siempre (nunca está Collapsed) aunque esté invisible.
        double frameWidth = width;
        double frameHeight = height;
        if (_comboBridgeEnabled)
        {
            ComboWidget.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var comboHud = _profile.Animation.ComboHud;
            double comboX = comboHud is not null && double.IsFinite(comboHud.X)
                ? Math.Clamp(comboHud.X, 0, ComboHudSettings.MaxCoordinate) : 0;
            double comboY = comboHud is not null && double.IsFinite(comboHud.Y)
                ? Math.Clamp(comboHud.Y, 0, ComboHudSettings.MaxCoordinate) : 0;
            frameWidth = Math.Max(frameWidth, comboX + ComboWidget.DesiredSize.Width);
            frameHeight = Math.Max(frameHeight, comboY + ComboWidget.DesiredSize.Height);
        }

        // El aviso de hitos también flota: se reserva su hueco para que la ventana
        // no lo recorte aunque se coloque en la esquina inferior derecha.
        if (_toastSettings.Enabled)
        {
            ToastRoot.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double toastX = double.IsFinite(_toastAutoX) && _toastAutoX >= 0 ? _toastAutoX : 0;
            double toastY = double.IsFinite(_toastAutoY) && _toastAutoY >= 0 ? _toastAutoY : 0;
            double toastWidth = ToastRoot.DesiredSize.Width > 0 ? ToastRoot.DesiredSize.Width : ToastRoot.Width;
            double toastHeight = ToastRoot.DesiredSize.Height > 0 ? ToastRoot.DesiredSize.Height : _toastHeight;

            frameWidth = Math.Max(frameWidth, toastX + Math.Max(0, toastWidth));
            frameHeight = Math.Max(frameHeight, toastY + Math.Max(0, toastHeight));
        }

        // Franja reservada para las notas que salen al pulsar cada tecla: encima
        // de las teclas si viajan hacia arriba, o debajo si viajan hacia abajo.
        // Se recorta a lo que quepa en pantalla para no empujar el HUD fuera de
        // vista; si se acorta, las notas se desvanecen antes de llegar al borde.
        var anim = _profile.Animation;
        double desiredBand = hasKeys && anim.ShowNotes ? NoteField.BandHeight(anim) : 0;
        bool up = anim.NoteDirection != NoteScrollDirection.Down;
        double baseHeight = frameHeight + 16 + HudBar.ActualHeight + 8;
        double topBand = 0;
        double bottomBand = 0;

        if (desiredBand > 0)
        {
            double logicalTop = double.IsNaN(Top) ? double.NaN : Top + _appliedTopBand;

            if (double.IsNaN(logicalTop))
            {
                // Todavía sin posición en pantalla: se reserva la franja completa.
                if (up) topBand = desiredBand;
                else bottomBand = desiredBand;
            }
            else if (up)
            {
                double room = Math.Max(0, logicalTop - SystemParameters.VirtualScreenTop);
                topBand = Math.Min(desiredBand, room);
            }
            else
            {
                double screenBottom = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
                double room = Math.Max(0, screenBottom - (logicalTop + baseHeight));
                bottomBand = Math.Min(desiredBand, room);
            }
        }

        KeysCanvas.Margin = new Thickness(0, topBand, 0, 0);
        ApplyTopBand(topBand);

        ApplyChromaKey();

        if (hasKeys)
        {
            Width = Math.Max(200, frameWidth + 16);
            Height = Math.Max(140, baseHeight + topBand + bottomBand);
            return;
        }

        // Un perfil sin teclas deja solo la barra HUD. Se mide la barra para ajustar
        // el ancho y se reserva sitio abajo para la barra de «mover ventana», que se
        // superpone al canvas y quedaría recortada con el alto justo del HUD.
        HudBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double hudWidth = HudBar.DesiredSize.Width > 0 ? HudBar.DesiredSize.Width : 320;
        double hudHeight = HudBar.DesiredSize.Height > 0 ? HudBar.DesiredSize.Height : 36;

        Width = Math.Max(EmptyMinWidth, Math.Max(hudWidth, frameWidth) + 16);
        Height = Math.Max(120, Math.Max(hudHeight + 16 + MoveBarReserve, frameHeight + 16));
    }

    /// <summary>
    /// Compensa el alto reservado encima de las teclas (notas hacia arriba)
    /// desplazando la ventana lo mismo hacia arriba: las teclas no se mueven en
    /// pantalla y el HUD queda por encima de la franja de notas.
    /// </summary>
    private void ApplyTopBand(double topBand)
    {
        double delta = topBand - _appliedTopBand;
        _appliedTopBand = topBand;
        if (Math.Abs(delta) < 0.01) return;
        if (!double.IsNaN(Top)) Top -= delta;
    }

    /// <summary>
    /// Adopta una copia de trabajo del panel y reaplica el estilo sin reconstruir
    /// los visuales: permite ver los cambios en vivo sin perder los contadores.
    /// Si cambia el número de teclas hay que usar <see cref="SetProfile"/>.
    /// </summary>
    public void RefreshProfileStyle(OverlayProfile profile)
    {
        // Hay que reconstruir cuando cambia el conjunto de teclas, no solo el número:
        // quitar una y añadir otra deja el mismo conteo con visuales ya inexistentes.
        if (!SameKeySet(profile, _profile))
        {
            SetProfile(profile.Clone());
            return;
        }

        _profile = profile.Clone();
        RefreshProfileStyle();
    }

    private static bool SameKeySet(OverlayProfile a, OverlayProfile b)
    {
        if (a.Keys.Count != b.Keys.Count) return false;
        for (int i = 0; i < a.Keys.Count; i++)
            if (a.Keys[i].VirtualKey != b.Keys[i].VirtualKey) return false;
        return true;
    }

    /// <summary>Reaplica un perfil sin reconstruir (cambios de color, tamaño, modo).</summary>
    public void RefreshProfileStyle()
    {
        double scale = _profile.ClampedScale;
        double padding = Math.Max(0, _profile.Padding);

        foreach (var binding in _profile.Keys)
        {
            if (_visuals.TryGetValue(binding.VirtualKey, out var visual))
            {
                visual.ApplyGeometry(binding, scale, padding);
                visual.ApplyStaticStyle(_profile.Animation);
            }

            if (_animators.TryGetValue(binding.VirtualKey, out var animator))
                animator.ApplyBinding(binding);
        }

        _frameClock.TargetFps = _profile.Animation.ClampedFps;
        FileLabel.Text = _profile.Name;
        ApplyHudStyle();
        SyncComboBridge();
        ApplyComboHudStyle();
        RefreshCanvasSize();
    }

    /// <summary>
    /// Cambia de modo de juego regenerando el layout completo, pero conservando
    /// la escala, el margen y los ajustes visuales que ya eligió el usuario.
    /// </summary>
    public void ApplyGameMode(Func<OverlayProfile> factory)
    {
        if (_dirty)
        {
            var answer = MessageBox.Show(
                Loc.T("Msg_UnsavedMode"),
                Loc.T("Product_Name"),
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.OK) return;
        }

        var next = factory();
        next.KeyScale = _profile.KeyScale;
        next.Padding = _profile.Padding;
        next.Animation = _profile.Clone().Animation;

        SetProfile(next);
        _dirty = false;
    }

    // ------------------------------------------------------------------- HUD

    private void ApplyHudStyle()
    {
        var anim = _profile.Animation;

        var hud = Rgba.Parse(anim.HudBackgroundColor, new Rgba(0.8f, 0.055f, 0.067f, 0.094f));
        var brush = HudBar.Background as SolidColorBrush;
        if (brush is null || brush.IsFrozen)
        {
            brush = new SolidColorBrush();
            HudBar.Background = brush;
        }

        brush.Color = ColorInterop.ToColor(hud);
        HudBar.Opacity = Math.Clamp(anim.HudOpacity, 0.05, 1.0);

        // Fuente de la barra: una sola elección. Las casillas afectan a los
        // números grandes; las etiquetas pequeñas siguen como están.
        FontFamily hudFamily = FontChoice.Resolve(anim.HudFontFamily,
            new FontFamily(FontChoice.ComboNumberDefault));
        var hudWeight = anim.HudFontBold ? FontWeights.Bold : FontWeights.Normal;
        var hudStyle = anim.HudFontItalic ? FontStyles.Italic : FontStyles.Normal;

        TotalText.FontFamily = hudFamily;
        KpsText.FontFamily = hudFamily;
        PeakText.FontFamily = hudFamily;
        TotalText.FontWeight = hudWeight;
        KpsText.FontWeight = hudWeight;
        PeakText.FontWeight = hudWeight;
        TotalText.FontStyle = hudStyle;
        KpsText.FontStyle = hudStyle;
        PeakText.FontStyle = hudStyle;

        ApplyHudChrome(anim.HudStyle);
        ApplyHudAlignment(anim.HudAlignment);

        TotalGroup.Visibility = anim.ShowTotal ? Visibility.Visible : Visibility.Collapsed;
        PeakGroup.Visibility = anim.ShowPeak ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Coloca TOTAL/KPS/PEAK dentro de la barra. El nombre del perfil sigue a la
    /// derecha; cuando las métricas van a la derecha se les deja un hueco para que
    /// no se pisen.
    /// </summary>
    private void ApplyHudAlignment(HudAlignment alignment)
    {
        MetricsGroup.HorizontalAlignment = alignment switch
        {
            HudAlignment.Center => HorizontalAlignment.Center,
            HudAlignment.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Left
        };

        double gap = 0;
        if (alignment == HudAlignment.Right)
        {
            InfoGroup.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            gap = InfoGroup.DesiredSize.Width + 18;
        }

        MetricsGroup.Margin = new Thickness(0, 0, gap, 0);
    }

    /// <summary>
    /// Caja, borde y halo de la barra de métricas. La disposición y los tamaños no
    /// se tocan: solo cambia el marco, así que TOTAL/KPS/PEAK no se mueven.
    /// </summary>
    private void ApplyHudChrome(HudStyle style)
    {
        // Acento = el cian del KPS, que ya es el color de referencia de la barra.
        var accent = Rgba.Parse("#FF53D8FF", new Rgba(0.325f, 0.847f, 1f, 1f));
        var accentBrush = new SolidColorBrush(ColorInterop.ToColor(accent));
        accentBrush.Freeze();

        switch (style)
        {
            case HudStyle.Minimal:
                HudBar.BorderThickness = new Thickness(0);
                HudBar.CornerRadius = new CornerRadius(0);
                HudBar.Padding = new Thickness(0, 2, 0, 2);
                SetHudShadow(0.9);
                break;

            case HudStyle.Neon:
                HudBar.BorderThickness = new Thickness(1.5);
                HudBar.BorderBrush = accentBrush;
                HudBar.CornerRadius = new CornerRadius(8);
                HudBar.Padding = new Thickness(10, 6, 10, 6);

                var glow = new DropShadowEffect
                {
                    BlurRadius = 14,
                    ShadowDepth = 0,
                    Opacity = 0.75,
                    Color = ColorInterop.ToColor(accent)
                };
                glow.Freeze();
                HudBar.Effect = glow;
                SetHudShadow(0);
                break;

            case HudStyle.Pill:
                HudBar.BorderThickness = new Thickness(1);
                HudBar.BorderBrush = new SolidColorBrush(Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF));
                HudBar.CornerRadius = new CornerRadius(999);
                HudBar.Padding = new Thickness(14, 6, 14, 6);
                SetHudShadow(0);
                break;

            default:
                HudBar.BorderThickness = new Thickness(1);
                HudBar.BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
                HudBar.CornerRadius = new CornerRadius(8);
                HudBar.Padding = new Thickness(10, 6, 10, 6);
                SetHudShadow(0);
                break;
        }
    }

    /// <summary>Sombra de los números; 0 la retira. Es lo que sostiene el estilo Minimal sin caja.</summary>
    private void SetHudShadow(double opacity)
    {
        foreach (var text in new[] { TotalText, KpsText, PeakText })
        {
            if (opacity <= 0)
            {
                text.Effect = null;
                continue;
            }

            var shadow = new DropShadowEffect
            {
                BlurRadius = 9,
                ShadowDepth = 0,
                Opacity = opacity,
                Color = Colors.Black
            };
            shadow.Freeze();
            text.Effect = shadow;
        }
    }

    /// <summary>Fondo sólido para OBS cuando no se usa transparencia real.</summary>
    private void ApplyChromaKey()
    {
        var anim = _profile.Animation;

        if (anim.ChromaKeyEnabled)
        {
            var color = ColorInterop.ToColor(
                Rgba.Parse(anim.ChromaKeyColor, new Rgba(1f, 0f, 1f, 0f)));
            Background = new SolidColorBrush(color);
        }
        else
        {
            Background = Brushes.Transparent;
        }
    }

    /// <summary>Persiste el perfil actual (lo llama el panel de configuración).</summary>
    public void SaveProfile()
    {
        if (_store is null) return;

        try
        {
            _store.Save(_profile);
            PersistState();
            _dirty = false;
        }
        catch (IOException ex)
        {
            MessageBox.Show(Loc.F("Msg_SaveFailed", ex.Message), Loc.T("Product_Name"));
        }
    }

    // ------------------------------------------------------------------- frame

    private void OnFrame(double dt)
    {
        ProcessInput();

        long now = Stopwatch.GetTimestamp();
        var animation = _profile.Animation;
        bool refreshMetrics = (++_frameCounter % MetricsRefreshTicks) == 0;

        foreach (var (vk, animator) in _animators)
        {
            if (!_visuals.TryGetValue(vk, out var visual)) continue;

            animator.Advance((float)dt, animation);
            var state = animator.Compute(animation);

            _metrics.TryGet(vk, out var stats);
            long presses = stats?.TotalPresses ?? 0;
            // Calcular KPS por tecla solo cuando el texto se va a ver.
            double kps = refreshMetrics ? stats?.GetKps(now, _metrics.KpsWindowTicks) ?? 0 : double.NaN;

            visual.Update(state, animation, presses, kps, _editing);
        }

        _noteLayer.Update((float)dt, animation);

        PollComboBridge();
        UpdateComboWidget((float)dt);
        UpdateToast(dt);

        if (refreshMetrics)
        {
            _metrics.UpdatePeak(now);
            UpdateMetricsPanel(now);
        }
    }

    private void ProcessInput()
    {
        int count = _queue.Drain(_drainBuffer);
        if (count == 0) return;

        foreach (ref readonly var evt in _drainBuffer.AsSpan(0, count))
        {
            // Captura de tecla para el panel: mientras está activa, la primera
            // tecla física se entrega al panel y no se cuenta ni se anima. Va
            // antes que los atajos para que asignar Ctrl+Alt+S no abra nada.
            if (KeyCaptureSink is not null)
            {
                var sink = KeyCaptureSink;
                if (evt.Kind == InputEventKind.Down)
                {
                    int captured = evt.VirtualKey;
                    KeyCaptureSink = null;
                    Dispatcher.BeginInvoke(new Action(() => sink(captured)));
                }
                continue;
            }

            // Los atajos de control se evalúan antes que cualquier tecla del perfil:
            // si el usuario tiene "S" mapeada, Ctrl+Alt+S debe ganar.
            if (_exitHotkey.Feed(evt))
            {
                Dispatcher.BeginInvoke(new Action(() => ExitRequested?.Invoke()));
                continue;
            }

            if (_settingsHotkey.Feed(evt))
            {
                // Se sale del click-through para que el panel pueda recibir foco,
                // pero sin obligar al usuario a pulsar nada más.
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_clickThrough) SetClickThrough(false);
                    // Con el HUD del combo encendido, el atajo cae en la pestaña
                    // del combo; si no, en Visual, que es lo que ya hacía.
                    RaiseSettings(_profile.Animation.ComboHud?.Enabled == true
                        ? SettingsTab.Combo
                        : SettingsTab.Visual);
                }));
                continue;
            }

            if (_resetHotkey.Feed(evt))
            {
                ResetCounters();
                continue;
            }

            // Ctrl+Alt+M entra o sale del modo mover. Funciona también con
            // click-through activo, que es justo el estado en el que cuesta
            // llegar al menú con el mouse.
            if (_moveHotkey.Feed(evt))
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_moving) CommitWindowMove();
                    else BeginWindowMove();
                }));
                continue;
            }

            // Ctrl+Alt+C alterna el click-through sin abrir nada. Es el atajo que
            // sirve cuando el ratón atraviesa el overlay y no hay forma de llegar
            // al menú contextual.
            if (_clickThroughHotkey.Feed(evt))
            {
                Dispatcher.BeginInvoke(new Action(() => SetClickThrough(!_clickThrough)));
                continue;
            }

            bool editTriggered = _editHotkey.Feed(evt);
            if (editTriggered && !_clickThrough)
            {
                // Ctrl+Alt+E alterna juego/edición solo si el overlay no está en click-through
                // (en modo click-through no querríamos secuestrar el atajo del juego).
                SetEditing(!_editing);
            }

            if (_profile.IgnoreHotkeyModifierKeys && VirtualKeys.IsModifier(evt.VirtualKey))
                continue;

            if (!_animators.TryGetValue(evt.VirtualKey, out var animator)) continue;

            // Una tecla mapeada en el perfil significa que el usuario ya está
            // jugando: la banda de atajos sobra y se quita sin esperar al timer.
            if (evt.Kind == InputEventKind.Down && _hintTimer is not null) HideHotkeyHint();

            var stats = _metrics.Get(evt.VirtualKey);

            if (evt.Kind == InputEventKind.Down)
            {
                if (!stats.OnDown(evt.Timestamp)) continue;
                animator.OnPress();
                SpawnNote(animator.Binding);
            }
            else
            {
                stats.OnUp(evt.Timestamp);
                animator.OnRelease();
                ReleaseNote(evt.VirtualKey);
            }
        }
    }

    /// <summary>
    /// Lanza una nota desde el borde de la tecla pulsada (superior si viajan
    /// hacia arriba, inferior si van hacia abajo), centrada en su columna.
    /// </summary>
    private void SpawnNote(KeyBinding binding)
    {
        var anim = _profile.Animation;
        if (!anim.ShowNotes) return;

        double scale = _profile.ClampedScale;
        double padding = Math.Max(0, _profile.Padding);
        bool up = anim.NoteDirection == NoteScrollDirection.Up;

        double x = (binding.X + padding) * scale + binding.Width * scale * 0.5;
        double y = (binding.Y + padding + (up ? 0 : binding.Height)) * scale;

        Point anchor = KeysCanvas.TranslatePoint(new Point(x, y), NotesCanvas);
        var color = Rgba.Parse(binding.Color, new Rgba(0.33f, 0.85f, 1f, 1f));
        _noteLayer.Press(binding.VirtualKey, color, anchor, anim);
    }

    /// <summary>Suelta la nota de una tecla: corta su chorro o libera la nota larga.</summary>
    private void ReleaseNote(int virtualKey) => _noteLayer.Release(virtualKey, _profile.Animation);

    // ------------------------------------------------------------- puente combo

    /// <summary>Estado del puente de combo FNF (lo consume el widget y el panel).</summary>
    public ComboBridgeTracker ComboTracker => _comboTracker;

    /// <summary>Ruta efectiva del archivo del puente (siempre absoluta y válida).</summary>
    public string ComboBridgePath
    {
        get => _comboBridgePath;
        set
        {
            string resolved = ComboBridgeFile.ResolvePath(value);
            if (string.Equals(resolved, _comboBridgePath, StringComparison.OrdinalIgnoreCase)) return;

            _comboBridgePath = resolved;
            ClearComboBridgeState();
        }
    }

    /// <summary>True si el perfil activo tiene activado el HUD de combo.</summary>
    public bool ComboBridgeEnabled => _comboBridgeEnabled;

    /// <summary>
    /// Fija la ruta del puente desde el panel y la guarda como preferencia de
    /// aplicación (igual que el idioma, no depende de «Guardar perfil»).
    /// </summary>
    public void ApplyComboBridgePath(string? configured)
    {
        string? normalized = string.IsNullOrWhiteSpace(configured) ? null : configured.Trim();
        _settings.ComboBridgePath = normalized;

        ComboBridgePath = ComboBridgeFile.ResolvePath(normalized);

        if (_store is null) return;

        try { _store.SaveSettings(_settings); }
        catch (IOException) { /* sin disco: el cambio sigue vivo en esta sesión */ }
    }

    /// <summary>
    /// Recuerda el juego donde se acaba de instalar el adaptador. Se guarda en
    /// las preferencias para poder reparar la instalación con el juego cerrado.
    /// </summary>
    public void RememberComboGame(string? executablePath, BridgeEngine engine)
    {
        _settings.ComboGamePath = string.IsNullOrWhiteSpace(executablePath) ? null : executablePath.Trim();
        _settings.ComboGameEngine = engine == BridgeEngine.Unknown ? null : engine.ToString();

        if (_store is null) return;

        try { _store.SaveSettings(_settings); }
        catch (IOException) { /* sin disco: el dato sigue vivo en esta sesión */ }
    }

    /// <summary>Último juego instalado, reconstruido desde las preferencias.</summary>
    public FnfGame? LastComboGame
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_settings.ComboGamePath)) return null;

            var game = FnfGameInstaller.FromExecutable(_settings.ComboGamePath);

            // El motor detectado ahora manda: si la carpeta cambió de juego, se
            // repara con lo que hay en disco y no con el valor recordado.
            if (game.Engine == BridgeEngine.Unknown &&
                Enum.TryParse<BridgeEngine>(_settings.ComboGameEngine, out var remembered) &&
                remembered != BridgeEngine.Unknown)
            {
                game = game with { Engine = remembered };
            }

            return game;
        }
    }

    /// <summary>True si el puente está activo y ha recibido datos en los últimos 3 s.</summary>
    public bool IsComboBridgeActive =>
        _comboBridgeEnabled && _comboTracker.IsActive(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);

    /// <summary>
    /// Ajusta el receptor tras cambiar el perfil o la ruta: si el HUD se
    /// desactiva o cambia el archivo, se olvida la sesión anterior.
    /// </summary>
    private void SyncComboBridge()
    {
        bool enabled = _profile.Animation.ComboHud?.Enabled == true;
        string path = ComboBridgeFile.ResolvePath(_settings.ComboBridgePath);

        if (!enabled || !string.Equals(path, _comboBridgePath, StringComparison.OrdinalIgnoreCase))
            ClearComboBridgeState();

        _comboBridgeEnabled = enabled;
        _comboBridgePath = path;
        ComboWidget.IsHitTestVisible = enabled && _editing;
        if (!enabled) ComboWidget.Opacity = 0;
        UpdateComboTexts();
    }

    private void ClearComboBridgeState()
    {
        _comboTracker.Reset();
        _comboFileWriteUtc = DateTime.MinValue;
        _comboFileLength = -1;
        _nextComboPollTicks = 0;
        _comboHitAnim = 0;
        _comboMissAnim = 0;
        _comboDragging = false;
        ResetComboVisuals();
        UpdateComboTexts();
    }

    /// <summary>
    /// Sondea el archivo del puente como mucho cada 50 ms. Solo lee cuando
    /// cambian la fecha o el tamaño, comparte el archivo con el escritor y no
    /// marca como leída una escritura parcial (se reintenta en el siguiente
    /// sondeo).
    /// </summary>
    private void PollComboBridge()
    {
        // El aviso de hitos recibe datos del juego aunque el HUD esté oculto.
        bool toastActive = _profile.Animation.ComboHud?.Toast?.Enabled == true;
        if (!_comboBridgeEnabled && !toastActive) return;

        long now = Stopwatch.GetTimestamp();
        if (now < _nextComboPollTicks) return;
        _nextComboPollTicks = now + ComboBridgePollTicks;

        string path = _comboBridgePath;
        DateTime writeUtc;
        long length;

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return;

            writeUtc = info.LastWriteTimeUtc;
            length = info.Length;
            if (writeUtc == _comboFileWriteUtc && length == _comboFileLength) return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return;
        }

        string text;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            text = reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Archivo bloqueado o truncado en este instante: se reintenta luego.
            return;
        }

        if (!ComboSnapshot.TryParse(text, out var snapshot)) return;

        // Solo se marca como leído lo que se ha parseado bien.
        _comboFileWriteUtc = writeUtc;
        _comboFileLength = length;

        ApplyComboSnapshot(snapshot, now / (double)Stopwatch.Frequency);
    }

    private void ApplyComboSnapshot(ComboSnapshot snapshot, double nowSeconds)
    {
        var update = _comboTracker.Apply(snapshot, nowSeconds);

        if (update.Reaction == ComboReaction.Hit)
        {
            _comboHitAnim = 1.0;
        }
        else if (update.Reaction == ComboReaction.Miss)
        {
            _comboHitAnim = 0.0;
            _comboMissAnim = 1.0;
        }
        else if (update.Reaction == ComboReaction.Reset)
        {
            _comboHitAnim = 0.0;
            _comboMissAnim = 0.0;
        }

        if (update.Changed) UpdateComboTexts();

        // Aviso de hito: al reiniciar la canción se rearma; si no, se avisa del
        // hito más alto cruzado al subir el combo.
        if (update.Reaction == ComboReaction.Reset)
        {
            _toastTracker.Reset();
            _toastTracker.Apply(_comboTracker.Combo, _comboTracker.Session, _toastSettings.Repeat);
        }
        else if (update.Changed)
        {
            CheckToastMilestone();
        }
    }

    // ------------------------------------------------------------ toast (hito)

    /// <summary>
    /// Lee los ajustes del aviso del perfil, recarga la lista de imágenes y
    /// recoloca la capa. Se llama al aplicar cualquier cambio de estilo.
    /// </summary>
    private void ApplyToastStyle()
    {
        var hud = _profile.Animation.ComboHud ?? new ComboHudSettings();
        _toastSettings = hud.Toast ?? new ComboToastSettings();

        _toastImages.Load(_toastSettings.Images);
        _toastDuration = double.IsFinite(_toastSettings.Duration)
            ? Math.Clamp(_toastSettings.Duration, ComboToastSettings.MinSeconds, ComboToastSettings.MaxSeconds)
            : ComboToastSettings.DefaultSeconds;

        double width = double.IsFinite(_toastSettings.Width)
            ? Math.Clamp(_toastSettings.Width, ComboToastSettings.MinWidth, ComboToastSettings.MaxWidth)
            : ComboToastSettings.DefaultWidth;

        ToastRoot.Width = width;

        // La altura sale de la proporción de la imagen; sin imagen, una caja cómoda.
        double height = width * 0.38;
        if (_toastBitmap is { PixelWidth: > 0, PixelHeight: > 0 } bitmap)
            height = width * bitmap.PixelHeight / bitmap.PixelWidth;

        _toastHeight = Math.Clamp(height, 24, 1600);
        ToastRoot.Height = _toastHeight;

        ToastRoot.Opacity = 0;
        ToastSlide.X = 0;
        ToastSlide.Y = 0;
        ToastScale.ScaleX = 1;
        ToastScale.ScaleY = 1;
        _toastVisible = false;
        _toastElapsed = 0;

        ApplyToastChrome();
        PositionToast();
    }

    /// <summary>
    /// Elige entre imagen y caja dibujada por código con los colores del HUD:
    /// con imagen, el marco queda transparente y la imagen manda; sin imagen, el
    /// borde cian del número hace de marco.
    /// </summary>
    private void ApplyToastChrome()
    {
        bool hasImage = _toastBitmap is not null;

        if (hasImage)
        {
            ToastImage.Source = _toastBitmap;
            ToastImage.Visibility = Visibility.Visible;
            ToastFrame.Background = Brushes.Transparent;
            ToastFrame.BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        }
        else
        {
            ToastImage.Source = null;
            ToastImage.Visibility = Visibility.Collapsed;

            Color accent = ColorInterop.ToColor(_comboNumberColor);
            ToastFrame.Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x0B, 0x0E, 0x16));
            ToastFrame.BorderBrush = new SolidColorBrush(Color.FromArgb(0xCC, accent.R, accent.G, accent.B));
        }

        _toastTextBrush.Color = ColorInterop.ToColor(_comboNumberColor);
        ToastNumber.Foreground = _toastTextBrush;
        ToastComboLabel.Foreground = new SolidColorBrush(Color.FromArgb(
            0xCC, _toastTextBrush.Color.R, _toastTextBrush.Color.G, _toastTextBrush.Color.B));

        ToastNumber.FontFamily = ComboValueText.FontFamily;
        ToastNumber.FontWeight = ComboValueText.FontWeight;
        ToastComboLabel.FontFamily = ComboMaxLabel.FontFamily;

        double width = ToastRoot.Width > 0 ? ToastRoot.Width : ComboToastSettings.DefaultWidth;
        ToastNumber.FontSize = Math.Max(12, width * 0.135);
        ToastComboLabel.FontSize = Math.Max(8, width * 0.042);
    }

    /// <summary>
    /// Coloca el aviso: donde el usuario lo arrastró o, si nunca lo movió,
    /// justo bajo el HUD de combo dentro del área sobrante del overlay.
    /// </summary>
    private void PositionToast()
    {
        double width = ToastRoot.Width > 0 ? ToastRoot.Width : ComboToastSettings.DefaultWidth;

        double x = _toastSettings.X;
        double y = _toastSettings.Y;

        if (!double.IsFinite(x) || x < 0)
        {
            double hudX = double.IsFinite(_profile.Animation.ComboHud?.X ?? 0) ? _profile.Animation.ComboHud!.X : 0;
            x = Math.Max(0, hudX);
        }

        if (!double.IsFinite(y) || y < 0)
        {
            double hudY = double.IsFinite(_profile.Animation.ComboHud?.Y ?? 0) ? _profile.Animation.ComboHud!.Y : 0;
            double hudHeight = ComboWidget.ActualHeight > 1 ? ComboWidget.ActualHeight : 64;
            y = hudY + hudHeight + 8;
        }

        x = Math.Clamp(x, 0, ComboHudSettings.MaxCoordinate);
        y = Math.Clamp(y, 0, ComboHudSettings.MaxCoordinate);

        _toastAutoX = x;
        _toastAutoY = y;

        Canvas.SetLeft(ToastRoot, x);
        Canvas.SetTop(ToastRoot, y);

        // Evita que el aviso salga cortado por la derecha del lienzo.
        if (ToastCanvas.ActualWidth > 0 && x + width > ToastCanvas.ActualWidth)
            Canvas.SetLeft(ToastRoot, Math.Max(0, ToastCanvas.ActualWidth - width));
    }

    /// <summary>Lanza el aviso de un hito concreto con una imagen de la lista.</summary>
    private void ShowToast(int milestone)
    {
        if (!_toastSettings.Enabled) return;

        int index = ComboToastPicker.Pick(_toastImages.Count, _toastSettings.RandomImage,
            _toastRandom, _toastImageIndex);

        if (index >= 0 && index != _toastImageIndex)
        {
            _toastBitmap = _toastImages.Get(index);
            _toastImageIndex = index;
        }

        ApplyToastStyle();

        ToastNumber.Text = milestone.ToString(CultureInfo.InvariantCulture);
        _toastElapsed = 0;
        _toastVisible = true;
        PositionToast();
    }

    /// <summary>
    /// Consulta el tracker de hitos con el combo actual y dispara el aviso si toca.
    /// </summary>
    private void CheckToastMilestone()
    {
        if (!_toastSettings.Enabled) return;

        int? milestone = _toastTracker.Apply(
            _comboTracker.Combo, _comboTracker.Session, _toastSettings.Repeat);

        if (milestone is { } value) ShowToast(value);
    }

    /// <summary>Anima el aviso cada frame: entrada, espera y salida.</summary>
    private void UpdateToast(double dt)
    {
        if (!_toastVisible)
        {
            if (ToastRoot.Opacity > 0) ToastRoot.Opacity = 0;
            return;
        }

        _toastElapsed += dt;

        double duration = Math.Max(_toastDuration, ToastInSeconds + ToastOutSeconds + 0.1);
        double elapsed = _toastElapsed;

        if (elapsed >= duration)
        {
            _toastVisible = false;
            ToastRoot.Opacity = 0;
            ToastSlide.Y = 0;
            ToastScale.ScaleX = 1;
            ToastScale.ScaleY = 1;
            return;
        }

        double opacityScale = Math.Clamp(_toastSettings.Opacity, ComboToastSettings.MinOpacity, ComboToastSettings.MaxOpacity);
        double travel = Math.Max(8, _toastHeight * 0.18);

        if (elapsed < ToastInSeconds)
        {
            // Entrada: sube desde abajo con rebote suave y aparece.
            double t = elapsed / ToastInSeconds;
            double eased = 1 - Math.Pow(1 - t, 3);
            double overshoot = Math.Sin(t * Math.PI) * 0.06;

            ToastRoot.Opacity = opacityScale * Math.Clamp(t * 1.6, 0, 1);
            ToastSlide.Y = travel * (1 - eased);
            ToastScale.ScaleX = 0.88 + 0.12 * eased + overshoot;
            ToastScale.ScaleY = 0.88 + 0.12 * eased + overshoot;
            return;
        }

        double outStart = duration - ToastOutSeconds;
        if (elapsed >= outStart)
        {
            double t = (elapsed - outStart) / ToastOutSeconds;
            double eased = t * t;

            ToastRoot.Opacity = opacityScale * (1 - Math.Clamp(t, 0, 1));
            ToastSlide.Y = -travel * eased;
            ToastScale.ScaleX = 1 - 0.06 * eased;
            ToastScale.ScaleY = 1 - 0.06 * eased;
            return;
        }

        // Mantenido: un latido muy leve para que no parezca congelado.
        double hold = (elapsed - ToastInSeconds) / Math.Max(0.001, outStart - ToastInSeconds);
        double beat = Math.Sin(hold * Math.PI * 2) * 0.008;

        ToastRoot.Opacity = opacityScale;
        ToastSlide.Y = 0;
        ToastScale.ScaleX = 1 + beat;
        ToastScale.ScaleY = 1 + beat;
    }

    // ---- Arrastre del aviso en modo edición ----

    private void ToastRoot_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_editing || !_toastSettings.Enabled) return;

        _toastDragOriginX = Canvas.GetLeft(ToastRoot);
        _toastDragOriginY = Canvas.GetTop(ToastRoot);
        if (double.IsNaN(_toastDragOriginX)) _toastDragOriginX = _toastAutoX;
        if (double.IsNaN(_toastDragOriginY)) _toastDragOriginY = _toastAutoY;

        _toastDragStart = e.GetPosition(ToastCanvas);
        _toastDragging = true;

        ToastRoot.CaptureMouse();
        e.Handled = true;
    }

    private void ToastRoot_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_toastDragging) return;
        if (e.LeftButton != MouseButtonState.Pressed) return;

        var pos = e.GetPosition(ToastCanvas);
        double dx = pos.X - _toastDragStart.X;
        double dy = pos.Y - _toastDragStart.Y;

        double x = Math.Clamp(Math.Round((_toastDragOriginX + dx) / 2) * 2, 0, ComboHudSettings.MaxCoordinate);
        double y = Math.Clamp(Math.Round((_toastDragOriginY + dy) / 2) * 2, 0, ComboHudSettings.MaxCoordinate);

        _toastSettings.X = x;
        _toastSettings.Y = y;
        _toastAutoX = x;
        _toastAutoY = y;

        Canvas.SetLeft(ToastRoot, x);
        Canvas.SetTop(ToastRoot, y);
        _dirty = true;
        e.Handled = true;
    }

    private void ToastRoot_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_toastDragging) return;

        ToastRoot.ReleaseMouseCapture();
        _toastDragging = false;
        e.Handled = true;
    }

    private void UpdateComboTexts()
    {
        bool hasData = _comboTracker.HasData;
        ComboValueText.Text = (hasData ? _comboTracker.Combo : 0).ToString(CultureInfo.InvariantCulture);
        ComboMaxText.Text = (hasData ? _comboTracker.MaxCombo : 0).ToString(CultureInfo.InvariantCulture);
        ComboMissCountText.Text = (hasData ? _comboTracker.Misses : 0).ToString(CultureInfo.InvariantCulture);
        double accuracy = hasData ? _comboTracker.Accuracy : 0;
        ComboAccText.Text = (accuracy * 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>Aplica tamaño, color, opacidad y posición guardados en el perfil.</summary>
    private void ApplyComboHudStyle()
    {
        var hud = _profile.Animation.ComboHud ?? new ComboHudSettings();
        double size = double.IsFinite(hud.Size)
            ? Math.Clamp(hud.Size, ComboHudSettings.MinSize, ComboHudSettings.MaxSize)
            : ComboHudSettings.DefaultSize;
        double x = double.IsFinite(hud.X) ? Math.Clamp(hud.X, 0, ComboHudSettings.MaxCoordinate) : 0;
        double y = double.IsFinite(hud.Y) ? Math.Clamp(hud.Y, 0, ComboHudSettings.MaxCoordinate) : 0;

        var parsed = Rgba.Parse(hud.Color, Rgba.White);
        _comboBaseColor = new Rgba(parsed.R, parsed.G, parsed.B, 1f);

        _comboNumberColor = PartColor(hud.Number, _comboBaseColor);
        _comboStatsColor = PartColor(hud.Stats, _comboBaseColor);
        _comboMissColor = PartColor(hud.Miss, _comboBaseColor);

        _comboNumberStyle = hud.Number.Style;
        _comboStatsStyle = hud.Stats.Style;
        _comboMissStyle = hud.Miss.Style;
        _comboNumberIntensity = Math.Clamp(hud.Number.Intensity, ComboPartSettings.MinIntensity, ComboPartSettings.MaxIntensity);
        _comboStatsIntensity = Math.Clamp(hud.Stats.Intensity, ComboPartSettings.MinIntensity, ComboPartSettings.MaxIntensity);
        _comboMissIntensity = Math.Clamp(hud.Miss.Intensity, ComboPartSettings.MinIntensity, ComboPartSettings.MaxIntensity);

        double opacity = double.IsFinite(hud.Opacity)
            ? Math.Clamp(hud.Opacity, ComboHudSettings.MinOpacity, ComboHudSettings.MaxOpacity)
            : ComboHudSettings.DefaultOpacity;
        _comboOpacity = opacity * Math.Clamp((double)parsed.A, 0.0, 1.0);

        ComboValueText.FontSize = size;
        double secondary = Math.Max(11, size * 0.30);
        double label = Math.Max(9, size * 0.20);
        double miss = Math.Max(14, size * 0.44);

        ComboMaxText.FontSize = secondary;
        ComboMissCountText.FontSize = secondary;
        ComboAccText.FontSize = secondary;
        ComboMaxLabel.FontSize = label;
        ComboMissLabel.FontSize = label;
        ComboAccLabel.FontSize = label;
        ComboMissText.FontSize = miss;

        // Tipografía del HUD: sin elección, el número conserva Consolas y las
        // estadísticas Segoe UI; con elección, las dos partes la comparten.
        FontFamily numberFamily = FontChoice.Resolve(hud.FontFamily,
            new FontFamily(FontChoice.ComboNumberDefault));
        FontFamily statsFamily = FontChoice.Resolve(hud.FontFamily,
            new FontFamily(FontChoice.ComboStatsDefault));
        var weight = hud.FontBold ? FontWeights.Bold : FontWeights.Normal;
        var style = hud.FontItalic ? FontStyles.Italic : FontStyles.Normal;

        ComboValueText.FontFamily = numberFamily;
        ComboValueText.FontWeight = weight;
        ComboValueText.FontStyle = style;

        ComboMaxText.FontFamily = statsFamily;
        ComboMissCountText.FontFamily = statsFamily;
        ComboAccText.FontFamily = statsFamily;
        ComboMaxText.FontWeight = weight;
        ComboMissCountText.FontWeight = weight;
        ComboAccText.FontWeight = weight;
        ComboMaxText.FontStyle = style;
        ComboMissCountText.FontStyle = style;
        ComboAccText.FontStyle = style;

        ComboMaxLabel.FontFamily = statsFamily;
        ComboMissLabel.FontFamily = statsFamily;
        ComboAccLabel.FontFamily = statsFamily;
        ComboMaxLabel.FontStyle = style;
        ComboMissLabel.FontStyle = style;
        ComboAccLabel.FontStyle = style;

        ComboMissText.FontFamily = statsFamily;
        ComboMissText.FontWeight = weight;
        ComboMissText.FontStyle = style;

        Canvas.SetLeft(ComboWidget, x);
        Canvas.SetTop(ComboWidget, y);

        ResetComboVisuals();

        // El aviso de hitos cuelga del mismo estilo: tamaño, colores y posición.
        ApplyToastStyle();
    }

    private void ResetComboVisuals()
    {
        ResetPartTransform(ComboNumberScale, ComboNumberSlide);
        ResetPartTransform(ComboStatsScale, ComboStatsSlide);
        ResetPartTransform(ComboMissScale, ComboMissSlide);
        ComboMissText.Opacity = 0;

        _comboValueBrush.Color = ColorInterop.ToColor(_comboNumberColor);

        Color stats = ColorInterop.ToColor(_comboStatsColor);
        _comboSecondaryBrush.Color = Color.FromArgb(184, stats.R, stats.G, stats.B);
        _comboLabelBrush.Color = Color.FromArgb(128, stats.R, stats.G, stats.B);

        ComboMissText.Foreground = new SolidColorBrush(ColorInterop.ToColor(_comboMissColor));
    }

    private static void ResetPartTransform(ScaleTransform scale, TranslateTransform slide)
    {
        scale.ScaleX = 1;
        scale.ScaleY = 1;
        slide.X = 0;
        slide.Y = 0;
    }

    /// <summary>Color efectivo de una parte: el suyo o, si está vacío, el del número.</summary>
    private static Rgba PartColor(ComboPartSettings part, Rgba fallback) =>
        Rgba.TryParse(part.Color, out var color) ? color : fallback;

    /// <summary>
    /// Actualiza visibilidad y animación del widget cada frame: cada parte
    /// (número, estadísticas y aviso MISS) usa su propio estilo e intensidad;
    /// el widget solo se muestra si el puente está activo o en modo edición.
    /// </summary>
    private void UpdateComboWidget(float dt)
    {
        if (!_comboBridgeEnabled)
        {
            if (ComboWidget.Opacity != 0) ComboWidget.Opacity = 0;
            return;
        }

        double nowSeconds = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        bool visible = _editing || _comboTracker.IsActive(nowSeconds);
        ComboWidget.Opacity = visible ? _comboOpacity : 0;

        if (dt > 0f)
        {
            _comboHitAnim = Math.Max(0, _comboHitAnim - dt / ComboHitAnimSeconds);
            _comboMissAnim = Math.Max(0, _comboMissAnim - dt / ComboMissAnimSeconds);
        }

        if (!visible) return;

        float hit = (float)_comboHitAnim;
        float miss = (float)_comboMissAnim;

        AnimateComboPart(_comboNumberStyle, _comboNumberIntensity, hit, miss,
            ComboNumberScale, ComboNumberSlide);

        AnimateComboPart(_comboStatsStyle, _comboStatsIntensity, hit, miss,
            ComboStatsScale, ComboStatsSlide);

        AnimateComboPart(_comboMissStyle, _comboMissIntensity, hit, miss,
            ComboMissScale, ComboMissSlide);

        // El aviso MISS siempre se sacude: es feedback de fallo, no adorno.
        double shake = miss > 0
            ? Math.Sin((1.0 - miss) * Math.PI * 6.0)
              * Math.Min(10.0, ComboValueText.FontSize * 0.16)
              * Math.Pow(miss, 1.5)
            : 0;
        ComboMissSlide.X += shake;

        // Colores: el número se aclara al acertar y vira a rojo al fallar; las
        // estadísticas solo se aclaran; el MISS mantiene el color de su parte.
        Color numberBase = ColorInterop.ToColor(_comboNumberColor);
        double redMix = Math.Clamp(miss * 1.6, 0.0, 1.0);
        double whiteMix = Math.Clamp(hit * 0.35, 0.0, 1.0) * (1.0 - redMix);
        _comboValueBrush.Color = LerpColor(LerpColor(numberBase, ComboMissColor, redMix), Colors.White, whiteMix);

        Color statsBase = ColorInterop.ToColor(_comboStatsColor);
        Color statsHit = LerpColor(statsBase, Colors.White, Math.Clamp(hit * 0.35, 0.0, 1.0));
        _comboSecondaryBrush.Color = Color.FromArgb(184, statsHit.R, statsHit.G, statsHit.B);
        _comboLabelBrush.Color = Color.FromArgb(128, statsHit.R, statsHit.G, statsHit.B);

        ComboMissText.Opacity = miss <= 0
            ? 0
            : Math.Clamp(miss * 2.0, 0.0, 1.0) * (0.55 + 0.45 * Math.Abs(Math.Sin(miss * Math.PI * 5.0)));
    }

    /// <summary>
    /// Aplica el estilo y la intensidad de una parte del HUD. <paramref name="hit"/>
    /// va de 1 (justo al acertar) a 0; <paramref name="miss"/> igual al fallar.
    /// </summary>
    private static void AnimateComboPart(ComboAnimationStyle style, double intensity,
        float hit, float miss, ScaleTransform scale, TranslateTransform slide)
    {
        ResetPartTransform(scale, slide);
        if (style == ComboAnimationStyle.None) return;

        double k = Math.Clamp(intensity, 0.0, 1.0);
        double t = 1.0 - hit;            // tiempo transcurrido desde el acierto (0..1)
        double beat = Math.Clamp(hit, 0.0, 1.0);

        switch (style)
        {
            case ComboAnimationStyle.Pulse:
            {
                double s = 1.0 + 0.22 * k * beat * beat;
                scale.ScaleX = s;
                scale.ScaleY = s;
                break;
            }

            case ComboAnimationStyle.Pop:
            {
                // Crece de golpe y vuelve con un rebote elástico que se apaga.
                double s = 1.0 + k * 0.42 * Math.Exp(-4.5 * t) * Math.Sin(Math.PI * (0.5 + t * 2.2));
                s = Math.Max(0.7, s);
                scale.ScaleX = s;
                scale.ScaleY = s;
                break;
            }

            case ComboAnimationStyle.Bounce:
            {
                // Salta hacia arriba y cae, perdiendo altura en cada rebote.
                double lift = k * 34.0 * Math.Abs(Math.Sin(Math.PI * t * 2.0)) * Math.Exp(-3.4 * t);
                slide.Y = -lift * (1.0 - Math.Clamp(miss, 0.0, 1.0) * 0.5);
                break;
            }

            case ComboAnimationStyle.Slide:
            {
                // Entra desde la izquierda y se asienta.
                slide.X = -k * 56.0 * beat * beat;
                break;
            }

            case ComboAnimationStyle.Flip:
            {
                // Gira sobre su eje vertical: se comprime en horizontal y vuelve.
                double squeeze = Math.Clamp(Math.Abs(Math.Cos(Math.PI * t * 1.6)) * Math.Exp(-3.0 * t), 0.0, 1.0);
                scale.ScaleX = 1.0 - k * 0.92 * squeeze;
                break;
            }

            case ComboAnimationStyle.Burn:
            {
                // Parpadeo rápido y temblor mínimo, como una llama.
                double flicker = 0.5 + 0.5 * Math.Sin(t * 62.0 + beat * 8.0);
                double s = 1.0 + k * 0.10 * flicker * beat;
                scale.ScaleX = s;
                scale.ScaleY = s;
                slide.X = k * 1.6 * Math.Sin(t * 48.0) * beat;
                break;
            }
        }
    }

    private static Color LerpColor(Color a, Color b, double t)
    {
        double k = Math.Clamp(t, 0.0, 1.0);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * k),
            (byte)Math.Round(a.G + (b.G - a.G) * k),
            (byte)Math.Round(a.B + (b.B - a.B) * k));
    }

    // ---- Arrastre del widget de combo en modo edición ----

    private void ComboWidget_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_editing || !_comboBridgeEnabled) return;

        var hud = _profile.Animation.ComboHud;
        if (hud is null) return;

        _comboDragOriginX = hud.X;
        _comboDragOriginY = hud.Y;
        _comboDragStart = e.GetPosition(ComboCanvas);
        _comboDragging = true;

        ComboWidget.CaptureMouse();
        e.Handled = true;
    }

    private void ComboWidget_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_comboDragging) return;
        if (e.LeftButton != MouseButtonState.Pressed) return;

        var hud = _profile.Animation.ComboHud;
        if (hud is null) return;

        var pos = e.GetPosition(ComboCanvas);
        double dx = pos.X - _comboDragStart.X;
        double dy = pos.Y - _comboDragStart.Y;

        // Snap a 2 px, igual que las teclas.
        hud.X = Math.Clamp(Math.Round((_comboDragOriginX + dx) / 2) * 2, 0, ComboHudSettings.MaxCoordinate);
        hud.Y = Math.Clamp(Math.Round((_comboDragOriginY + dy) / 2) * 2, 0, ComboHudSettings.MaxCoordinate);

        Canvas.SetLeft(ComboWidget, hud.X);
        Canvas.SetTop(ComboWidget, hud.Y);
        RefreshCanvasSize();
        _dirty = true;
        e.Handled = true;
    }

    private void ComboWidget_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_comboDragging) return;

        ComboWidget.ReleaseMouseCapture();
        _comboDragging = false;
        e.Handled = true;
    }

    private void UpdateMetricsPanel(long now)
    {
        if (!MetricsPanelVisible) return;

        TotalText.Text = _metrics.GrandTotal.ToString();
        KpsText.Text = _metrics.TotalKps(now).ToString("0.0");
        PeakText.Text = _metrics.PeakKps.ToString("0.0");
    }

    public void ResetCounters()
    {
        // Lanzar un release defensivo evita barras colgadas si el usuario resetea manteniendo la tecla.
        _metrics.ResetAll();
        TotalText.Text = "0";
        KpsText.Text = "0.0";
        PeakText.Text = "0.0";
    }

    public bool MetricsPanelVisible
    {
        get => HudBar.Visibility == Visibility.Visible;
        set
        {
            HudBar.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            _settings.MetricsVisible = value;
        }
    }

    // ------------------------------------------------------------------- modos

    public bool ClickThrough => _clickThrough;

    public void SetClickThrough(bool enabled)
    {
        bool changed = _clickThrough != enabled;

        _clickThrough = enabled;
        NativeMethods.SetClickThrough(this, enabled);
        NativeMethods.SetTopmost(this, true);

        if (enabled) SetEditing(false);

        UpdateStatusText();
        UpdateStatusVisibility();
        Focusable = !enabled;

        // El recordatorio de atajos se enseña al entrar en click-through: es el
        // momento exacto en que el ratón deja de llegar al overlay y el menú
        // contextual queda fuera de alcance.
        if (changed && enabled) ShowHotkeyHint();
        else if (changed && !enabled) HideHotkeyHint();
    }

    /// <summary>
    /// Muestra la banda de atajos durante unos segundos. Si ya estaba visible se
    /// reinicia la cuenta atrás, para que un doble Ctrl+Alt+C no la deje colgada.
    /// </summary>
    private void ShowHotkeyHint()
    {
        _hintTimer?.Stop();
        ClickThroughHint.Visibility = Visibility.Visible;

        var timer = new DispatcherTimer { Interval = HotkeyHintDuration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (ReferenceEquals(_hintTimer, timer)) HideHotkeyHint();
        };

        _hintTimer = timer;
        timer.Start();
    }

    private void HideHotkeyHint()
    {
        _hintTimer?.Stop();
        _hintTimer = null;
        ClickThroughHint.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// El pie de estado vive en la misma esquina que la barra de mover: si ambos
    /// se muestran a la vez, el pie asoma por debajo. Mientras se mueve la
    /// ventana queda oculto y vuelve al salir.
    /// </summary>
    private void UpdateStatusVisibility()
    {
        StatusBar.Visibility = _clickThrough || _moving
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    public bool Editing => _editing;

    public void SetEditing(bool enabled)
    {
        if (enabled && _clickThrough)
            SetClickThrough(false);

        _editing = enabled;
        EditOverlay.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        ModeText.Text = enabled ? Loc.T("Mode_Edit") : Loc.T("Mode_Game");

        foreach (var visual in _visuals.Values)
        {
            if (enabled) AttachDragHandlers(visual);
            else DetachDragHandlers(visual);
        }

        // El widget de combo solo recibe el ratón en edición (para arrastrarlo).
        ComboWidget.IsHitTestVisible = enabled && _comboBridgeEnabled;
        if (enabled && _comboBridgeEnabled) UpdateComboTexts();
        else if (_comboDragging)
        {
            ComboWidget.ReleaseMouseCapture();
            _comboDragging = false;
        }

        // El aviso de hitos también se arrastra en edición (si está activado).
        bool toastDraggable = enabled && _toastSettings.Enabled;
        ToastRoot.IsHitTestVisible = toastDraggable;
        if (toastDraggable)
        {
            PositionToast();
        }
        else if (_toastDragging)
        {
            ToastRoot.ReleaseMouseCapture();
            _toastDragging = false;
        }

        if (enabled) Activate();
    }

    private void AttachDragHandlers(KeyVisual visual)
    {
        visual.MouseLeftButtonDown -= Visual_MouseLeftButtonDown;
        visual.MouseMove -= Visual_MouseMove;
        visual.MouseLeftButtonUp -= Visual_MouseLeftButtonUp;
        visual.MouseLeftButtonDown += Visual_MouseLeftButtonDown;
        visual.MouseMove += Visual_MouseMove;
        visual.MouseLeftButtonUp += Visual_MouseLeftButtonUp;
    }

    private void DetachDragHandlers(KeyVisual visual)
    {
        visual.MouseLeftButtonDown -= Visual_MouseLeftButtonDown;
        visual.MouseMove -= Visual_MouseMove;
        visual.MouseLeftButtonUp -= Visual_MouseLeftButtonUp;
    }

    private void Visual_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_editing || sender is not KeyVisual visual) return;

        _dragTarget = visual;
        _dragBinding = visual.Binding;
        _dragOriginX = _dragBinding.X;
        _dragOriginY = _dragBinding.Y;
        _dragStart = e.GetPosition(KeysCanvas);
        _dragging = true;

        visual.CaptureMouse();
        e.Handled = true;
    }

    private void Visual_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || _dragTarget is null || _dragBinding is null) return;
        if (e.LeftButton != MouseButtonState.Pressed) return;

        var pos = e.GetPosition(KeysCanvas);
        double scale = _profile.ClampedScale;
        double dx = (pos.X - _dragStart.X) / scale;
        double dy = (pos.Y - _dragStart.Y) / scale;

        // Snap a 2 px: permite alinear columnas a mano sin pelear con el cursor.
        _dragBinding.X = Math.Round(Math.Max(0, _dragOriginX + dx) / 2) * 2;
        _dragBinding.Y = Math.Round(Math.Max(0, _dragOriginY + dy) / 2) * 2;

        _dragTarget.ApplyGeometry(_dragBinding, scale, Math.Max(0, _profile.Padding));
        KeysCanvas.Width = Math.Max(1, _profile.ContentWidth);
        KeysCanvas.Height = Math.Max(1, _profile.ContentHeight);
        _dirty = true;
    }

    private void Visual_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragTarget is null) return;

        _dragTarget.ReleaseMouseCapture();
        _dragging = false;
        _dragTarget = null;
        _dragBinding = null;

        e.Handled = true;
    }

    // ---------------------------------------------------------- menú contextual

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // En modo mover, el clic izquierdo agarra la ventana completa.
        if (_moving)
        {
            BeginWindowDrag();
            e.Handled = true;
            return;
        }

        // Con click-through activo el sistema no entrega clics al overlay: el menú
        // solo puede abrirse desde el atajo Ctrl+Alt+S.
        if (_clickThrough) return;

        // El primer clic de la sesión explica los atajos: con el click-through
        // desactivado por defecto es el camino más probable para llegar aquí.
        if (!_firstClickHintShown)
        {
            _firstClickHintShown = true;
            ShowHotkeyHint();
        }

        OverlayMenu.PlacementTarget = Root;
        OverlayMenu.IsOpen = true;
        e.Handled = true;
    }

    private void Root_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_moving || !_moveDragging) return;

        FollowCursor();
        e.Handled = true;
    }

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_moving || !_moveDragging) return;

        _moveDragging = false;
        e.Handled = true;
    }

    // ------------------------------------------------------- mover ventana

    public bool Moving => _moving;

    /// <summary>
    /// Entra en modo mover: quita el click-through para poder agarrar la ventana
    /// y muestra una barra con «Fijar aquí» y «Cancelar».
    /// </summary>
    public void BeginWindowMove()
    {
        if (_moving) return;

        _moveWasClickThrough = _clickThrough;
        _moveWasEditing = _editing;

        if (_clickThrough) SetClickThrough(false);
        if (_editing) SetEditing(false);

        _moving = true;
        _moveDragging = false;

        MoveBar.Visibility = Visibility.Visible;
        Cursor = Cursors.SizeAll;
        FitMoveBar();
        UpdateStatusVisibility();
        Activate();
    }

    /// <summary>
    /// Agranda la ventana lo necesario para que la barra de mover quepa completa.
    /// La ventana se dimensiona al contenido de las teclas, que suele ser más
    /// estrecha que la barra: sin esto los botones se cortan por el borde.
    /// </summary>
    private void FitMoveBar()
    {
        // La barra está oculta: hay que medirla a mano antes de leer su tamaño.
        MoveBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var bar = MoveBar.DesiredSize;

        double contentWidth = Math.Max(1, _profile.ContentWidth);
        double contentHeight = Math.Max(1, _profile.ContentHeight);
        double hud = HudBar.Visibility == Visibility.Visible ? HudBar.ActualHeight + 8 : 0;

        // El margen del Root es 8 por lado y la barra lleva 6 abajo.
        Width = Math.Max(Width, Math.Max(contentWidth, bar.Width) + 16 + 8);
        Height = Math.Max(Height, contentHeight + hud + bar.Height + 16 + 12);
    }

    /// <summary>Vuelve al tamaño derivado del perfil al salir del modo mover.</summary>
    private void RestoreCanvasSize() => RefreshCanvasSize();

    /// <summary>Confirma la posición actual, la persiste y sale del modo mover.</summary>
    public void CommitWindowMove()
    {
        if (!_moving) return;

        _moving = false;
        _moveDragging = false;
        Cursor = Cursors.Arrow;
        MoveBar.Visibility = Visibility.Collapsed;
        RestoreCanvasSize();

        _settings.WindowLeft = Left;
        _settings.WindowTop = Top + _appliedTopBand;
        PersistState();

        RestoreAfterMove();
    }

    /// <summary>Devuelve la ventana a donde estaba y sale del modo mover.</summary>
    public void CancelWindowMove()
    {
        if (!_moving) return;

        if (_settings.WindowLeft is double left && _settings.WindowTop is double top &&
            !double.IsNaN(left) && !double.IsNaN(top))
        {
            Left = left;
            // La posición guardada no incluye la franja de notas de arriba.
            Top = top - _appliedTopBand;
        }

        _moving = false;
        _moveDragging = false;
        Cursor = Cursors.Arrow;
        MoveBar.Visibility = Visibility.Collapsed;
        RestoreCanvasSize();

        RestoreAfterMove();
    }

    /// <summary>Devuelve el overlay al modo juego o edición que tuviera antes.</summary>
    private void RestoreAfterMove()
    {
        if (_moveWasEditing) SetEditing(true);
        if (_moveWasClickThrough) SetClickThrough(true);
    }

    /// <summary>Captura el desfase entre el cursor y la esquina de la ventana.</summary>
    private void BeginWindowDrag()
    {
        if (!NativeMethods.GetCursorPos(out var cursor)) return;

        // PointToScreen devuelve píxeles físicos, igual que GetCursorPos, así que
        // el desfase queda en las mismas unidades que usará FollowCursor.
        var origin = PointToScreen(new Point(0, 0));
        _moveGrabOffset = new Point(cursor.X - origin.X, cursor.Y - origin.Y);

        _moveDragging = true;
    }

    /// <summary>
    /// Coloca la ventana para que el punto agarrado quede bajo el cursor. Se lee
    /// el cursor del sistema en píxeles físicos y se convierte a unidades WPF,
    /// evitando la realimentación de medir la ventana mientras se mueve.
    /// </summary>
    private void FollowCursor()
    {
        if (!NativeMethods.GetCursorPos(out var cursor)) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        double targetX = cursor.X - _moveGrabOffset.X;
        double targetY = cursor.Y - _moveGrabOffset.Y;

        Left = targetX / dpi.DpiScaleX;
        Top = targetY / dpi.DpiScaleY;
    }

    private void MoveFix_Click(object sender, RoutedEventArgs e) => CommitWindowMove();

    private void MoveCancel_Click(object sender, RoutedEventArgs e) => CancelWindowMove();

    private void Menu_Move_Click(object sender, RoutedEventArgs e) => BeginWindowMove();

    private void RaiseSettings(SettingsTab tab) => OpenSettingsRequested?.Invoke(tab);

    private void OverlayMenu_Opened(object sender, RoutedEventArgs e)
    {
        MenuClickThrough.IsChecked = _clickThrough;
        MenuEditing.IsChecked = _editing;
        MenuMetrics.IsChecked = MetricsPanelVisible;

        SyncLanguageMenu();
        UpdateMenuUpdateLabel();

        if (!_gameModeMenuBuilt)
        {
            BuildGameModeMenu();
            _gameModeMenuBuilt = true;
        }

        foreach (var item in MenuGameMode.Items.OfType<MenuItem>())
            item.IsChecked = item.Tag is GameModeChoice choice && choice.Label == _profile.Name;
    }

    /// <summary>Marca en el submenú «Idioma» el que está activo.</summary>
    private void SyncLanguageMenu()
    {
        MenuLangSpanish.IsChecked = Loc.Current == AppLanguage.Spanish;
        MenuLangEnglish.IsChecked = Loc.Current == AppLanguage.English;
    }

    private void Menu_Language_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag }) return;

        var language = Loc.Parse(tag);
        if (language == Loc.Current)
        {
            SyncLanguageMenu();
            return;
        }

        ApplyLanguage(language);
    }

    /// <summary>
    /// Cambia el idioma de la interfaz y lo guarda como preferencia de aplicación.
    /// No depende de «Guardar perfil»: el idioma no forma parte del layout.
    /// </summary>
    public void ApplyLanguage(AppLanguage language)
    {
        _settings.Language = language.ToString();
        Loc.SetLanguage(language);

        if (_store is null) return;

        try { _store.SaveSettings(_settings); }
        catch (IOException) { /* sin disco: el cambio sigue vivo en esta sesión */ }
    }

    private void BuildGameModeMenu()
    {
        for (int columns = 1; columns <= 12; columns++)
        {
            int n = columns;
            MenuGameMode.Items.Add(CreateChoice(new GameModeChoice($"{n}K", () => FactoryPresets.GameMode(n))));
        }

        MenuGameMode.Items.Add(new Separator());

        MenuGameMode.Items.Add(CreateChoice(new GameModeChoice("DFJK", FactoryPresets.Dfjk)));
        MenuGameMode.Items.Add(CreateChoice(new GameModeChoice("WASD", FactoryPresets.Wasd)));
        MenuGameMode.Items.Add(CreateChoice(new GameModeChoice("ZXNM", FactoryPresets.Zxnm)));
    }

    private MenuItem CreateChoice(GameModeChoice choice)
    {
        var item = new MenuItem { Header = choice.Label, IsCheckable = true, Tag = choice };
        item.Click += Choice_Click;
        return item;
    }

    private void Choice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: GameModeChoice choice }) return;

        // El menú se cierra por su cuenta; el cambio de layout se pide al cerrar
        // el evento para no reentrar en WPF mientras el popup sigue abierto.
        Dispatcher.BeginInvoke(new Action(() => ApplyGameMode(choice.Factory)));
    }

    private void Menu_Visual_Click(object sender, RoutedEventArgs e) => RaiseSettings(SettingsTab.Visual);

    private void Menu_Combo_Click(object sender, RoutedEventArgs e) => RaiseSettings(SettingsTab.Combo);

    private void Menu_Size_Click(object sender, RoutedEventArgs e) => RaiseSettings(SettingsTab.Size);

    private void Menu_Keys_Click(object sender, RoutedEventArgs e) => RaiseSettings(SettingsTab.Keys);

    private void Menu_ClickThrough_Click(object sender, RoutedEventArgs e) =>
        SetClickThrough(MenuClickThrough.IsChecked);

    private void Menu_Editing_Click(object sender, RoutedEventArgs e) =>
        SetEditing(MenuEditing.IsChecked);

    private void Menu_Metrics_Click(object sender, RoutedEventArgs e) =>
        MetricsPanelVisible = MenuMetrics.IsChecked;

    private void Menu_Reset_Click(object sender, RoutedEventArgs e) => ResetCounters();

    private void Menu_Save_Click(object sender, RoutedEventArgs e) => SaveProfile();

    private void Menu_Update_Click(object sender, RoutedEventArgs e)
    {
        // El menú se cierra por su cuenta; la ventana se abre después para no
        // reentrar en WPF mientras el popup sigue vivo.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_pendingRelease is { } release) ShowUpdateWindow(release);
            else CheckForUpdatesAsync(manual: true);
        }));
    }

    /// <summary>
    /// Consulta GitHub una vez por sesión. Al arrancar solo avisa con un diálogo
    /// escueto; desde el menú abre la ventana con el changelog.
    /// </summary>
    public void CheckForUpdatesAsync(bool manual)
    {
        _ = CheckForUpdatesCoreAsync(manual);
    }

    private async Task CheckForUpdatesCoreAsync(bool manual)
    {
        if (!manual)
        {
            // Cortesía: dejar que el primer frame se dibuje antes de ir a la red.
            await Task.Delay(1500).ConfigureAwait(true);
        }

        ReleaseInfo? release = await UpdateService.FindNewerReleaseAsync().ConfigureAwait(true);

        if (release is null)
        {
            if (manual)
            {
                MessageBox.Show(
                    Loc.T("Update_UpToDate"),
                    Loc.T("Product_Name"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            return;
        }

        // Una versión descartada no vuelve a avisar; una posterior sí.
        if (!manual && IsDismissed(release)) return;

        _pendingRelease = release;
        UpdateMenuUpdateLabel();

        if (manual) ShowUpdateWindow(release);
        else ShowUpdateNotice(release);
    }

    private bool IsDismissed(ReleaseInfo release) =>
        UpdateChecker.TryParseTag(_settings.DismissedVersion, out var dismissed)
        && dismissed >= release.Version;

    private bool IsNewerThanInstalled(ReleaseInfo release) =>
        UpdateChecker.IsNewer(release.Version, UpdateService.CurrentVersion);

    private void ShowUpdateNotice(ReleaseInfo release)
    {
        MessageBox.Show(
            Loc.F("Update_Available", UpdateChecker.Format(release.Version)),
            Loc.T("Product_Name"),
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void ShowUpdateWindow(ReleaseInfo release)
    {
        // El overlay vive en click-through y sin foco: el aviso necesita ser una
        // ventana normal, activable y con entrada en la barra de tareas.
        var window = new UpdateWindow(release, UpdateService.CurrentVersion);
        window.Closed += (_, _) =>
        {
            if (!window.Accepted) DismissUpdate(release);
            else _pendingRelease = null;

            UpdateMenuUpdateLabel();
        };
        window.Show();
        window.Activate();
    }

    /// <summary>Recuerda la versión que el usuario decidió no instalar.</summary>
    private void DismissUpdate(ReleaseInfo release)
    {
        _settings.DismissedVersion = release.Tag;

        try
        {
            _store?.SaveSettings(_settings);
        }
        catch (IOException)
        {
            // Si no se puede escribir, el aviso volverá en el próximo arranque.
        }
    }

    private void UpdateMenuUpdateLabel()
    {
        MenuUpdate.Header = _pendingRelease is { } release && IsNewerThanInstalled(release)
            ? Loc.F("Menu_UpdateAvailable", UpdateChecker.Format(release.Version))
            : Loc.T("Menu_Update");
    }

    private void Menu_Exit_Click(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();

    /// <summary>Opción del submenú de modo de juego (etiqueta + generador de perfil).</summary>
    private sealed record GameModeChoice(string Label, Func<OverlayProfile> Factory);
}
