using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KeyOverlay.App.Interop;
using KeyOverlay.App.Localization;
using KeyOverlay.App.Rendering;
using KeyOverlay.Core.Animation;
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
    Size = 1,
    Keys = 2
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
        _settings.WindowTop = Top;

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

        ProfileChanged?.Invoke(profile);

        if (persist) PersistState();
    }

    private void RebuildVisuals()
    {
        KeysCanvas.Children.Clear();
        _visuals.Clear();
        _animators.Clear();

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

        ApplyChromaKey();

        if (hasKeys)
        {
            Width = Math.Max(200, width + 16);
            Height = Math.Max(140, height + 16 + HudBar.ActualHeight + 8);
            return;
        }

        // Un perfil sin teclas deja solo la barra HUD. Se mide la barra para ajustar
        // el ancho y se reserva sitio abajo para la barra de «mover ventana», que se
        // superpone al canvas y quedaría recortada con el alto justo del HUD.
        HudBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double hudWidth = HudBar.DesiredSize.Width > 0 ? HudBar.DesiredSize.Width : 320;
        double hudHeight = HudBar.DesiredSize.Height > 0 ? HudBar.DesiredSize.Height : 36;

        Width = Math.Max(EmptyMinWidth, hudWidth + 16);
        Height = Math.Max(120, hudHeight + 16 + MoveBarReserve);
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

        TotalGroup.Visibility = anim.ShowTotal ? Visibility.Visible : Visibility.Collapsed;
        PeakGroup.Visibility = anim.ShowPeak ? Visibility.Visible : Visibility.Collapsed;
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
                    RaiseSettings(SettingsTab.Visual);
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
            }
            else
            {
                stats.OnUp(evt.Timestamp);
                animator.OnRelease();
            }
        }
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
        _settings.WindowTop = Top;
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
            Top = top;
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
