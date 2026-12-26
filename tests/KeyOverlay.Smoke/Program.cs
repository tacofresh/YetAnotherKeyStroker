using System.Diagnostics;
using System.Text.Json;
using KeyOverlay.Core.Animation;
using KeyOverlay.Core.Bridge;
using KeyOverlay.Core.Input;
using KeyOverlay.Core.Models;
using KeyOverlay.Core.Stats;
using KeyOverlay.Core.Storage;

namespace KeyOverlay.Smoke;

/// <summary>
/// Pruebas de humo del core. Sin framework de tests ni NuGet: un contador de
/// fallos y un código de salida distinto de cero si algo se rompe, para poder
/// colgarlo de un script de build.
/// </summary>
internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        Console.WriteLine("KeyOverlay — smoke tests del core");
        Console.WriteLine(new string('-', 56));

        Queue_ShouldPreserveOrder();
        Queue_ShouldNotBlockWhenFull();
        Queue_ShouldDrainUpToCapacity();
        Stats_ShouldCountDownUpPairs();
        Stats_ShouldIgnoreDuplicateDown();
        Stats_ShouldComputeKpsInWindow();
        Stats_ShouldExpireOldPresses();
        Metrics_ShouldAggregateAndTrackPeak();
        Metrics_ShouldResetCounters();
        VirtualKeys_ShouldParseLettersAndSpecial();
        Hotkey_ShouldFireRegardlessOfKeyOrder();
        Hotkey_ShouldFireOncePerPress();
        Animator_ShouldBeFrameRateIndependent();
        Animator_ShouldClampLaneHeight();
        Animator_ShouldApplyCustomBorder();
        Animator_ShouldAnimateBorder();
        Notes_ShouldSpawnTravelAndFade();
        Notes_ShouldSustainHeldKeys();
        Notes_ShouldAllowCustomBandHeight();
        Combo_ShouldParseTolerantSnapshot();
        Combo_ShouldRejectInvalidJson();
        Combo_ShouldTrackHitsAndMisses();
        Combo_ShouldResetOnSessionChangeAndRollback();
        Combo_ShouldTrackActivityAndMaxCombo();
        Combo_ShouldNormalizeAccuracyAndFallback();
        Combo_ShouldNormalizeHudSettings();
        Combo_ShouldMigratePartSettings();
        Combo_ShouldRecognizeMilestones();
        Combo_ShouldDetectCrossedMilestone();
        Combo_ShouldTrackToastRepeatModes();
        Combo_ShouldPickToastImages();
        Profiles_ShouldSanitizeFontNames();
        Profiles_ShouldSanitizeHudStyleAndAlignment();
        Combo_ShouldResolveBridgeFileAndSettingsPath();
        Combo_ShouldBuildScriptsAndDetectEngine();
        Animator_ShouldAnimateNewModes();
        Rgba_ShouldParseHexFormats();
        Hsv_ShouldConvertAndRoundTrip();
        Profiles_ShouldRoundTripJson();
        Profiles_ShouldPreserveFactoryPresets();
        Profiles_ShouldCloneIndependently();
        GameMode_ShouldGenerateExpectedColumns();
        GameMode_ShouldKeepSpaceInOddModes();
        GameMode_ShouldBeSymmetricColors();
        Scale_ShouldAffectContentSize();
        Scale_ShouldNotMutateBindings();
        Canvas_ShouldOverrideContentSize();
        Migration_ShouldLoadLegacyJsonAndRoundTrip();

        Console.WriteLine(new string('-', 56));
        Console.WriteLine($"OK: {_passed}   Fallos: {_failed}");

        return _failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- cola SPSC

    private static void Queue_ShouldPreserveOrder()
    {
        var queue = new InputEventQueue(16);

        for (int i = 0; i < 5; i++)
            queue.Enqueue(new InputEvent(65 + i, InputEventKind.Down, i));

        var buffer = new InputEvent[8];
        int count = queue.Drain(buffer);

        Check("cola: drena los 5 eventos", count == 5, $"drenó {count}");
        Check("cola: respeta el orden FIFO",
            buffer[0].VirtualKey == 65 && buffer[4].VirtualKey == 69,
            $"primero={buffer[0].VirtualKey} último={buffer[4].VirtualKey}");
    }

    private static void Queue_ShouldNotBlockWhenFull()
    {
        var queue = new InputEventQueue(8); // capacidad útil 7
        for (int i = 0; i < 40; i++)
            queue.Enqueue(new InputEvent(68, InputEventKind.Down, i));

        Check("cola: descarta en vez de bloquear al llenarse", queue.DroppedCount == 33, $"dropped={queue.DroppedCount}");
    }

    private static void Queue_ShouldDrainUpToCapacity()
    {
        var queue = new InputEventQueue(64);
        for (int i = 0; i < 20; i++)
            queue.Enqueue(new InputEvent(70, InputEventKind.Down, i));

        var small = new InputEvent[6];
        int first = queue.Drain(small);
        int rest = queue.Drain(new InputEvent[64]);

        Check("cola: Drain respeta el tamaño del span", first == 6, $"primero={first}");
        Check("cola: el resto sigue disponible", rest == 14, $"resto={rest}");
    }

    // ---------------------------------------------------------------- stats

    private static void Stats_ShouldCountDownUpPairs()
    {
        var stats = new KeyStats(68);

        stats.OnDown(100);
        bool duplicate = stats.OnDown(150);   // autorepeat
        stats.OnUp(200);
        stats.OnDown(300);

        Check("stats: cuenta pulsaciones reales", stats.TotalPresses == 2, $"total={stats.TotalPresses}");
        Check("stats: descarta el segundo Down sin Up", !duplicate, "aceptó un autorepeat");
        Check("stats: queda marcada como pulsada", stats.IsDown, "IsDown=false");
        Check("stats: mide la duración de la pulsación", stats.LastHoldTicks == 100, $"hold={stats.LastHoldTicks}");
    }

    private static void Stats_ShouldIgnoreDuplicateDown()
    {
        var stats = new KeyStats(70);

        for (int i = 0; i < 10; i++) stats.OnDown(i * 10);

        Check("stats: 10 Down seguidos cuentan como 1", stats.TotalPresses == 1, $"total={stats.TotalPresses}");
    }

    private static void Stats_ShouldComputeKpsInWindow()
    {
        var stats = new KeyStats(74);
        long freq = Stopwatch.Frequency; // 1 segundo en ticks

        // Tres pulsaciones separadas 0.2 s, todas dentro de la ventana de 1 s.
        stats.OnDown(0); stats.OnUp(10);
        stats.OnDown(freq / 5); stats.OnUp(freq / 5 + 10);
        stats.OnDown(freq / 5 * 2);

        // now = 0.5 s: las tres siguen dentro de la ventana.
        double kps = stats.GetKps(freq / 2, freq);

        Check("stats: KPS = pulsaciones dentro de la ventana", Math.Abs(kps - 3) < 0.001, $"kps={kps:0.000}");
    }

    private static void Stats_ShouldExpireOldPresses()
    {
        var stats = new KeyStats(75);
        long freq = Stopwatch.Frequency;

        // Una pulsación hace "2 segundos" y otra hace 0.1 s.
        stats.OnDown(-2 * freq); stats.OnUp(-2 * freq + 10);
        stats.OnDown(freq / 10); stats.OnUp(freq / 10 + 10);

        double kps = stats.GetKps(freq / 5, freq);
        int inWindow = stats.CountInWindow(freq / 5, freq);

        Check("stats: las pulsaciones viejas salen de la ventana", inWindow == 1, $"en ventana={inWindow}");
        Check("stats: KPS refleja solo lo reciente", Math.Abs(kps - 1) < 0.001, $"kps={kps:0.000}");
    }

    private static void Metrics_ShouldAggregateAndTrackPeak()
    {
        var metrics = new SessionMetrics { KpsWindowTicks = Stopwatch.Frequency };
        long freq = Stopwatch.Frequency;

        metrics.Get(68).OnDown(0);
        metrics.Get(70).OnDown(0);
        metrics.Get(74).OnDown(freq / 10);

        metrics.UpdatePeak(freq / 4);

        Check("metrics: total global suma las teclas", metrics.GrandTotal == 3, $"total={metrics.GrandTotal}");
        Check("metrics: KPS global suma el de cada tecla", Math.Abs(metrics.TotalKps(freq / 4) - 3) < 0.001,
            $"kps={metrics.TotalKps(freq / 4):0.000}");
        Check("metrics: registra el pico", metrics.PeakKps >= 3, $"pico={metrics.PeakKps:0.000}");

        // Mucho después el pico no baja.
        metrics.UpdatePeak(10 * freq);
        Check("metrics: el pico no decae", metrics.PeakKps >= 3, $"pico={metrics.PeakKps:0.000}");
    }

    private static void Metrics_ShouldResetCounters()
    {
        var metrics = new SessionMetrics { KpsWindowTicks = Stopwatch.Frequency };
        metrics.Get(68).OnDown(0);
        metrics.UpdatePeak(0);

        metrics.ResetAll();

        Check("metrics: reset pone a cero total y pico",
            metrics.GrandTotal == 0 && metrics.PeakKps == 0,
            $"total={metrics.GrandTotal} pico={metrics.PeakKps}");
        Check("metrics: reset conserva las teclas registradas", metrics.All.Any(), "sin entradas");
    }

    // ---------------------------------------------------------------- teclas

    private static void VirtualKeys_ShouldParseLettersAndSpecial()
    {
        Check("vk: 'D' → 68", VirtualKeys.Parse("D") == 68, $"{VirtualKeys.Parse("D")}");
        Check("vk: 'd' insensible a mayúsculas", VirtualKeys.Parse("d") == 68, $"{VirtualKeys.Parse("d")}");
        Check("vk: 'Space' → 32", VirtualKeys.Parse("Space") == 32, $"{VirtualKeys.Parse("Space")}");
        Check("vk: 'K' → 75", VirtualKeys.Parse("K") == 75, $"{VirtualKeys.Parse("K")}");
        Check("vk: texto inválido → <=0", VirtualKeys.Parse("NoExiste") <= 0, $"{VirtualKeys.Parse("NoExiste")}");
        Check("vk: nombres de mouse son estables",
            VirtualKeys.MouseLeft == 0x01 && VirtualKeys.MouseX2 == 0x06,
            $"L={VirtualKeys.MouseLeft} X2={VirtualKeys.MouseX2}");
        Check("vk: Ctrl es modificador", VirtualKeys.IsModifier(VirtualKeys.Control), "no detectado");
        Check("vk: 'D' no es modificador", !VirtualKeys.IsModifier(68), "detectado como modificador");

        // Teclas que antes quedaban como "VK 0xXX": flechas ya existían, pero el
        // resto del teclado (multimedia, menú, navegador) no tenía nombre.
        Check("vk: 'Left' → 0x25", VirtualKeys.Parse("Left") == 0x25, $"{VirtualKeys.Parse("Left")}");
        Check("vk: 'Down' → 0x28", VirtualKeys.Parse("Down") == 0x28, $"{VirtualKeys.Parse("Down")}");
        Check("vk: 'Menu' → 0x5D", VirtualKeys.Parse("Menu") == 0x5D, $"{VirtualKeys.Parse("Menu")}");
        Check("vk: 'Mute' → 0xAD", VirtualKeys.Parse("Mute") == 0xAD, $"{VirtualKeys.Parse("Mute")}");
        Check("vk: 'Media Play' → 0xB3", VirtualKeys.Parse("Media Play") == 0xB3, $"{VirtualKeys.Parse("Media Play")}");
        Check("vk: 'Browser Back' → 0xA6", VirtualKeys.Parse("Browser Back") == 0xA6, $"{VirtualKeys.Parse("Browser Back")}");
        Check("vk: 'F24' → 0x87", VirtualKeys.Parse("F24") == 0x87, $"{VirtualKeys.Parse("F24")}");
        Check("vk: 'Num5' → 0x65", VirtualKeys.Parse("Num5") == 0x65, $"{VirtualKeys.Parse("Num5")}");

        // El parser acepta el nombre crudo de las teclas desconocidas, de modo que
        // un layout guardado con "VK 0x5D" sigue siendo editable.
        Check("vk: 'VK 0x5D' → 0x5D", VirtualKeys.Parse("VK 0x5D") == 0x5D, $"{VirtualKeys.Parse("VK 0x5D")}");
        Check("vk: '0x5D' → 0x5D", VirtualKeys.Parse("0x5D") == 0x5D, $"{VirtualKeys.Parse("0x5D")}");

        // El catálogo no debe repetir VKs: el desplegable mostraría duplicados.
        var catalog = VirtualKeys.Catalog();
        Check("vk: catálogo con entradas", catalog.Count >= 100, $"{catalog.Count}");
        Check("vk: catálogo sin duplicados",
            catalog.Select(p => p.VirtualKey).Distinct().Count() == catalog.Count,
            "hay VKs repetidos");
        Check("vk: catálogo con grupos conocidos",
            catalog.All(p => VirtualKeys.GroupOrder.Contains(p.Group)),
            "grupo desconocido en el catálogo");
        Check("vk: todas las entradas del catálogo tienen nombre propio",
            catalog.All(p => !VirtualKeys.GetDisplayName(p.VirtualKey).StartsWith("VK ")),
            "alguna entrada sale como VK 0xXX");
    }

    // ---------------------------------------------------------------- atajos

    private static void Hotkey_ShouldFireRegardlessOfKeyOrder()
    {
        int r = VirtualKeys.Parse("R");

        // Orden inverso: R primero, luego Alt y Ctrl.
        var matcher = new HotkeyMatcher("Ctrl+Alt+R");
        bool fired = matcher.Feed(Ev(r, InputEventKind.Down))
                   | matcher.Feed(Ev(VirtualKeys.Alt, InputEventKind.Down))
                   | matcher.Feed(Ev(VirtualKeys.Control, InputEventKind.Down));

        Check("atajo: dispara en orden R→Alt→Ctrl", fired, "no disparó");

        // Orden normal.
        var second = new HotkeyMatcher("Ctrl+Alt+R");
        bool fired2 = second.Feed(Ev(VirtualKeys.Control, InputEventKind.Down))
                    | second.Feed(Ev(VirtualKeys.Alt, InputEventKind.Down))
                    | second.Feed(Ev(r, InputEventKind.Down));

        Check("atajo: dispara en orden Ctrl→Alt→R", fired2, "no disparó");
    }

    private static void Hotkey_ShouldFireOncePerPress()
    {
        int r = VirtualKeys.Parse("R");
        var matcher = new HotkeyMatcher("Ctrl+Alt+R");
        matcher.Feed(Ev(VirtualKeys.Control, InputEventKind.Down));
        matcher.Feed(Ev(VirtualKeys.Alt, InputEventKind.Down));

        int fired = 0;
        if (matcher.Feed(Ev(r, InputEventKind.Down))) fired++;
        if (matcher.Feed(Ev(r, InputEventKind.Down))) fired++; // autorepeat
        if (matcher.Feed(Ev(r, InputEventKind.Down))) fired++;

        Check("atajo: no se repite mientras se mantiene", fired == 1, $"disparó {fired} veces");

        // Soltar R y volver a pulsar debe volver a disparar.
        matcher.Feed(Ev(r, InputEventKind.Up));
        bool again = matcher.Feed(Ev(r, InputEventKind.Down));

        Check("atajo: se rearma al soltar la tecla", again, "no volvió a disparar");

        var invalid = new HotkeyMatcher("esto no es un atajo");
        Check("atajo: un spec inválido no dispara", !invalid.IsValid, "se consideró válido");
    }

    // ---------------------------------------------------------------- animación

    private static void Animator_ShouldBeFrameRateIndependent()
    {
        var binding = new KeyBinding { VirtualKey = 68, Label = "D", Color = "#FF53D8FF" };
        var settings = new AnimationSettings
        {
            Mode = AnimationMode.ScrollingLane,
            LaneGrowthSpeed = 260,
            LaneMaxHeight = 1000   // que no tope, así medimos el crecimiento puro
        };

        // 0.5 s a 60 Hz.
        var slow = new KeyAnimator(binding);
        slow.OnPress();
        for (int i = 0; i < 30; i++) slow.Advance(1f / 60f, settings);

        // 0.5 s a 240 Hz.
        var fast = new KeyAnimator(binding);
        fast.OnPress();
        for (int i = 0; i < 120; i++) fast.Advance(1f / 240f, settings);

        float slowLane = slow.Compute(settings).LaneHeight;
        float fastLane = fast.Compute(settings).LaneHeight;

        Check("animación: el lane no depende del FPS",
            Math.Abs(slowLane - fastLane) < 0.5f,
            $"60Hz={slowLane:0.00} 240Hz={fastLane:0.00}");
        Check("animación: el lane crece al ritmo configurado",
            Math.Abs(slowLane - 130f) < 1f,
            $"altura={slowLane:0.00} (esperado ~130)");
    }

    private static void Animator_ShouldClampLaneHeight()
    {
        var binding = new KeyBinding { VirtualKey = 68, Color = "#FF53D8FF" };
        var settings = new AnimationSettings { LaneMaxHeight = 96, LaneGrowthSpeed = 5000 };

        var animator = new KeyAnimator(binding);
        animator.OnPress();
        for (int i = 0; i < 60; i++) animator.Advance(1f / 60f, settings);

        Check("animación: el lane respeta la altura máxima",
            Math.Abs(animator.Compute(settings).LaneHeight - 96f) < 0.01f,
            $"altura={animator.Compute(settings).LaneHeight:0.00}");
    }

    private static void Animator_ShouldApplyCustomBorder()
    {
        var settings = new AnimationSettings { Mode = AnimationMode.ScrollingLane };

        // Por defecto el marco mantiene el comportamiento original.
        var plain = new KeyAnimator(new KeyBinding { VirtualKey = 68, Color = "#FF53D8FF" });
        var plainState = plain.Compute(settings);
        Check("marco: por defecto mide 1.5 px",
            Math.Abs(plainState.BorderThickness - 1.5f) < 0.001f,
            $"grosor={plainState.BorderThickness:0.000}");

        // Grosor y color propios en reposo: se ve exactamente lo elegido.
        var custom = new KeyAnimator(new KeyBinding
        {
            VirtualKey = 68,
            Color = "#FF53D8FF",
            BorderThickness = 4,
            BorderColor = "#FFFF8800"
        });
        var rest = custom.Compute(settings);
        Check("marco: en reposo usa el grosor elegido",
            Math.Abs(rest.BorderThickness - 4f) < 0.001f,
            $"grosor={rest.BorderThickness:0.000}");
        Check("marco: usa el color elegido",
            Math.Abs(rest.BorderColor.R - 1f) < 0.002f
            && Math.Abs(rest.BorderColor.G - 0x88 / 255f) < 0.002f
            && Math.Abs(rest.BorderColor.B) < 0.002f,
            $"r={rest.BorderColor.R:0.000} g={rest.BorderColor.G:0.000} b={rest.BorderColor.B:0.000}");

        // Al pulsar, el pulso sigue engordando el marco y el color fijo se respeta.
        var pulse = new AnimationSettings { Mode = AnimationMode.PulseGlow };
        custom.OnPress();
        var pressed = custom.Compute(pulse);
        Check("marco: las animaciones siguen sumando grosor",
            pressed.BorderThickness > rest.BorderThickness + 1f,
            $"reposo={rest.BorderThickness:0.00} pulsado={pressed.BorderThickness:0.00}");
        Check("marco: el color propio se ilumina con la animación (no lo pisa)",
            Math.Abs(pressed.BorderColor.R - 1f) < 0.002f
            && pressed.BorderColor.G > 0x88 / 255f + 0.05f
            && pressed.BorderColor.B > 0.05f,
            $"r={pressed.BorderColor.R:0.000} g={pressed.BorderColor.G:0.000} b={pressed.BorderColor.B:0.000}");

        // Grosor 0 permitido: sin marco en reposo.
        var zero = new KeyAnimator(new KeyBinding { VirtualKey = 68, Color = "#FF53D8FF", BorderThickness = 0 });
        Check("marco: grosor 0 deja la tecla sin marco en reposo",
            Math.Abs(zero.Compute(settings).BorderThickness) < 0.001f,
            $"grosor={zero.Compute(settings).BorderThickness:0.000}");

        // ApplyBinding refresca el marco al editar el perfil en caliente.
        var refreshed = new KeyBinding
        {
            VirtualKey = 68,
            Color = "#FF53D8FF",
            BorderThickness = 2.5,
            BorderColor = "#FF00FF00"
        };
        zero.ApplyBinding(refreshed);
        var after = zero.Compute(settings);
        Check("marco: ApplyBinding aplica el nuevo grosor y color",
            Math.Abs(after.BorderThickness - 2.5f) < 0.001f
            && Math.Abs(after.BorderColor.G - 1f) < 0.002f
            && Math.Abs(after.BorderColor.R) < 0.002f,
            $"grosor={after.BorderThickness:0.000} r={after.BorderColor.R:0.000} g={after.BorderColor.G:0.000}");
    }

    private static void Animator_ShouldAnimateBorder()
    {
        var settings = new AnimationSettings { Mode = AnimationMode.ScrollingLane };
        const string custom = "#FFFF8800";
        var restRgb = Rgba.Parse(custom, Rgba.White);

        // Auto + color propio: en reposo se ve el color elegido y al pulsar se ilumina.
        var auto = new KeyAnimator(new KeyBinding
        {
            VirtualKey = 65,
            Color = "#FF53D8FF",
            BorderColor = custom,
            BorderThickness = 3
        });
        auto.Advance(1f, settings);
        var rest = auto.Compute(settings);
        Check("marco Auto: en reposo muestra el color propio",
            Math.Abs(rest.BorderColor.R - restRgb.R) < 0.002f
            && Math.Abs(rest.BorderColor.G - restRgb.G) < 0.002f
            && Math.Abs(rest.BorderColor.B) < 0.002f,
            rest.BorderColor.ToString());

        auto.OnPress();
        auto.Advance(1f / 120f, settings);
        var lit = auto.Compute(settings);
        Check("marco Auto: el color propio se ilumina al pulsar",
            lit.BorderColor.G > rest.BorderColor.G + 0.05f
            && lit.BorderColor.B > rest.BorderColor.B + 0.05f,
            $"reposo={rest.BorderColor} pulsado={lit.BorderColor}");

        auto.OnRelease();
        for (int i = 0; i < 60; i++) auto.Advance(1f / 60f, settings);
        var back = auto.Compute(settings);
        Check("marco Auto: vuelve al color propio tras el pulso",
            Math.Abs(back.BorderColor.G - restRgb.G) < 0.01f
            && Math.Abs(back.BorderColor.B) < 0.01f,
            back.BorderColor.ToString());

        // Pulso: late al pulsar y sigue latiendo mientras se mantiene.
        var pulse = new KeyAnimator(new KeyBinding
        {
            VirtualKey = 65,
            Color = "#FF53D8FF",
            BorderColor = custom,
            BorderThickness = 2,
            BorderAnimation = BorderAnimationMode.Pulse
        });
        pulse.Advance(1f, settings);
        var pulseRest = pulse.Compute(settings);
        Check("marco Pulso: en reposo conserva color y grosor elegidos",
            Math.Abs(pulseRest.BorderThickness - 2f) < 0.001f
            && Math.Abs(pulseRest.BorderColor.G - restRgb.G) < 0.002f,
            $"grosor={pulseRest.BorderThickness:0.000} color={pulseRest.BorderColor}");

        pulse.OnPress();
        var pulseHit = pulse.Compute(settings);
        Check("marco Pulso: al pulsar engorda y se ilumina",
            pulseHit.BorderThickness > 4f && pulseHit.BorderColor.B > 0.5f,
            $"grosor={pulseHit.BorderThickness:0.000} color={pulseHit.BorderColor}");

        for (int i = 0; i < 26; i++) pulse.Advance(1f / 120f, settings);
        var beatA = pulse.Compute(settings);
        for (int i = 0; i < 16; i++) pulse.Advance(1f / 120f, settings);
        var beatB = pulse.Compute(settings);
        Check("marco Pulso: sigue latiendo mientras se mantiene",
            Math.Abs(beatA.BorderThickness - beatB.BorderThickness) > 0.5f
            && beatA.BorderThickness > 2.2f && beatB.BorderThickness > 2.05f,
            $"a={beatA.BorderThickness:0.000} b={beatB.BorderThickness:0.000} base={pulseRest.BorderThickness:0.000}");

        // Respiración: ciclo continuo en reposo (2.4 s).
        var breathe = new KeyAnimator(new KeyBinding
        {
            VirtualKey = 65,
            Color = "#FF53D8FF",
            BorderColor = custom,
            BorderThickness = 2,
            BorderAnimation = BorderAnimationMode.Breathing
        });
        breathe.Advance(0.6f, settings);
        var bPeak = breathe.Compute(settings);
        breathe.Advance(1.2f, settings);
        var bLow = breathe.Compute(settings);
        Check("marco Respiración: brilla y se apaga en reposo",
            !breathe.IsDown
            && bPeak.BorderThickness > bLow.BorderThickness + 1f
            && bPeak.BorderColor.G > bLow.BorderColor.G + 0.15f,
            $"pico={bPeak.BorderThickness:0.000}/{bPeak.BorderColor} bajo={bLow.BorderThickness:0.000}/{bLow.BorderColor}");

        // Arcoíris: recorre los tonos, conserva grosor y alfa.
        var rainbow = new KeyAnimator(new KeyBinding
        {
            VirtualKey = 65,
            Color = "#FF53D8FF",
            BorderColor = "#80FF8800",
            BorderThickness = 2,
            BorderAnimation = BorderAnimationMode.Rainbow
        });
        var r1 = rainbow.Compute(settings);
        rainbow.Advance(1f, settings);
        var r2 = rainbow.Compute(settings);
        Check("marco Arcoíris: recorre los colores en reposo",
            Math.Abs(r1.BorderColor.R - r2.BorderColor.R) > 0.2f
            || Math.Abs(r1.BorderColor.B - r2.BorderColor.B) > 0.2f,
            $"{r1.BorderColor} -> {r2.BorderColor}");
        Check("marco Arcoíris: conserva el grosor y la opacidad",
            Math.Abs(r2.BorderThickness - 2f) < 0.001f
            && Math.Abs(r2.BorderColor.A - 0x80 / 255f) < 0.01f,
            $"grosor={r2.BorderThickness:0.000} alfa={r2.BorderColor.A:0.000}");

        // Destello: flash blanco al pulsar y vuelta al color elegido.
        var flash = new KeyAnimator(new KeyBinding
        {
            VirtualKey = 65,
            Color = "#FF53D8FF",
            BorderColor = custom,
            BorderThickness = 2,
            BorderAnimation = BorderAnimationMode.Flash
        });
        flash.Advance(1f, settings);
        var flashRest = flash.Compute(settings);
        flash.OnPress();
        var flashHit = flash.Compute(settings);
        flash.Advance(1f, settings);
        var flashAfter = flash.Compute(settings);
        Check("marco Destello: flash blanco y más grueso al pulsar",
            flashHit.BorderColor.R > 0.98f && flashHit.BorderColor.G > 0.98f
            && flashHit.BorderColor.B > 0.98f
            && flashHit.BorderThickness > flashRest.BorderThickness + 2f,
            $"grosor={flashHit.BorderThickness:0.000} color={flashHit.BorderColor}");
        Check("marco Destello: vuelve al color elegido tras el destello",
            Math.Abs(flashAfter.BorderColor.G - restRgb.G) < 0.003f
            && Math.Abs(flashAfter.BorderColor.B) < 0.003f
            && Math.Abs(flashAfter.BorderThickness - flashRest.BorderThickness) < 0.01f,
            $"grosor={flashAfter.BorderThickness:0.000} color={flashAfter.BorderColor}");

        // ApplyBinding cambia la animación del marco en caliente.
        var liveAnim = new KeyAnimator(new KeyBinding
        {
            VirtualKey = 65,
            Color = "#FF53D8FF",
            BorderColor = custom,
            BorderThickness = 2
        });
        var liveRest = liveAnim.Compute(settings);
        liveAnim.ApplyBinding(new KeyBinding
        {
            VirtualKey = 65,
            Color = "#FF53D8FF",
            BorderColor = custom,
            BorderThickness = 2,
            BorderAnimation = BorderAnimationMode.Rainbow
        });
        liveAnim.Advance(1f, settings);
        var liveRainbow = liveAnim.Compute(settings);
        Check("marco: ApplyBinding cambia la animación del marco en caliente",
            Math.Abs(liveRest.BorderColor.G - restRgb.G) < 0.002f
            && Math.Abs(liveRainbow.BorderColor.G - restRgb.G) > 0.2f,
            $"reposo={liveRest.BorderColor} arcoíris={liveRainbow.BorderColor}");

        // La animación del marco se guarda en el JSON del perfil.
        var json = JsonSerializer.Serialize(
            new KeyBinding { VirtualKey = 65, BorderAnimation = BorderAnimationMode.Breathing },
            Json.Options);
        var parsed = JsonSerializer.Deserialize<KeyBinding>(json, Json.Options);
        Check("marco: la animación viaja en el JSON del perfil",
            parsed is not null && parsed.BorderAnimation == BorderAnimationMode.Breathing
            && json.Contains("Breathing", StringComparison.Ordinal),
            json);
    }

    private static void Notes_ShouldSpawnTravelAndFade()
    {
        var anim = new AnimationSettings { ShowNotes = true, NoteSpeed = 180, NoteSize = 14, NoteOpacity = 0.9 };

        // Franja = 0,8 s de recorrido: 180 × 0,8 = 144 px; vida = 0,8 s.
        Check("notas: la franja crece con la velocidad",
            Math.Abs(NoteField.BandHeight(anim) - 144) < 0.01
            && Math.Abs(NoteField.Lifetime(anim) - 0.8) < 0.001,
            $"franja={NoteField.BandHeight(anim):0.00} vida={NoteField.Lifetime(anim):0.000}");

        // Velocidades extremas: la franja se mantiene entre 96 y 280 px.
        var slow = new AnimationSettings { ShowNotes = true, NoteSpeed = 20 };
        var fast = new AnimationSettings { ShowNotes = true, NoteSpeed = 900 };
        Check("notas: la franja respeta los límites con velocidades extremas",
            NoteField.BandHeight(slow) >= NoteField.MinBand
            && NoteField.BandHeight(fast) <= NoteField.MaxBand
            && NoteField.Lifetime(slow) > 1.5,
            $"lenta={NoteField.BandHeight(slow):0.0}/{NoteField.Lifetime(slow):0.00}s rápida={NoteField.BandHeight(fast):0.0}/{NoteField.Lifetime(fast):0.00}s");

        var field = new NoteField();
        var note = field.Spawn(68, new Rgba(0.33f, 0.85f, 1f, 1f), anim);
        Check("notas: nacen en el borde de la tecla y con «pop»",
            field.Notes.Count == 1 && note.Progress == 0f && note.Opacity == 0f && note.Scale < 0.8f,
            $"n={field.Notes.Count} p={note.Progress:0.00} op={note.Opacity:0.00} sc={note.Scale:0.00}");

        field.Advance(0.2f, anim); // 25 % del recorrido
        var mid = field.Notes[0];
        Check("notas: a mitad de recorrido avanzan y se ven",
            Math.Abs(mid.Progress - 0.25f) < 0.001f
            && Math.Abs(mid.Opacity - 0.9f) < 0.01f
            && Math.Abs(mid.Scale - 1f) < 0.06f,
            $"p={mid.Progress:0.000} op={mid.Opacity:0.000} sc={mid.Scale:0.000}");

        field.Advance(0.5f, anim); // 87,5 %: desvaneciéndose
        var late = field.Notes[0];
        Check("notas: al final se desvanecen y encogen",
            late.Progress > 0.85f && late.Opacity < 0.45f && late.Opacity > 0f && late.Scale < 0.95f,
            $"p={late.Progress:0.000} op={late.Opacity:0.000} sc={late.Scale:0.000}");

        field.Advance(0.12f, anim); // > 0,8 s: termina
        Check("notas: desaparecen al cruzar la franja",
            field.Notes.Count == 0, $"quedan={field.Notes.Count}");

        // Opacidad máxima configurable y tope de notas simultáneas.
        var dim = new AnimationSettings { ShowNotes = true, NoteOpacity = 0.5 };
        var field2 = new NoteField();
        field2.Spawn(65, Rgba.White, dim);
        field2.Advance(0.2f, dim);
        Check("notas: respetan la opacidad configurada",
            Math.Abs(field2.Notes[0].Opacity - 0.5f) < 0.01f,
            $"op={field2.Notes[0].Opacity:0.000}");

        for (int i = 0; i < 300; i++) field2.Spawn(65, Rgba.White, dim);
        Check("notas: hay un tope de notas simultáneas",
            field2.Notes.Count == 240, $"notas={field2.Notes.Count}");

        dim.ShowNotes = false;
        field2.Advance(0.016f, dim);
        Check("notas: al desactivarlas se retiran todas",
            field2.Notes.Count == 0, $"quedan={field2.Notes.Count}");

        // Los ajustes viajan en el JSON del perfil.
        var profile = new OverlayProfile
        {
            Animation = new AnimationSettings
            {
                ShowNotes = true,
                NoteStyle = NoteStyle.Comet,
                NoteDirection = NoteScrollDirection.Down,
                NoteSpeed = 300,
                NoteSize = 18,
                NoteOpacity = 0.7
            }
        };
        var json = JsonSerializer.Serialize(profile, Json.Options);
        var back = JsonSerializer.Deserialize<OverlayProfile>(json, Json.Options)!;
        Check("notas: ajustes viajan en el JSON del perfil",
            back.Animation.ShowNotes
            && back.Animation.NoteStyle == NoteStyle.Comet
            && back.Animation.NoteDirection == NoteScrollDirection.Down
            && Math.Abs(back.Animation.NoteSpeed - 300) < 0.001
            && Math.Abs(back.Animation.NoteSize - 18) < 0.001
            && Math.Abs(back.Animation.NoteOpacity - 0.7) < 0.001
            && json.Contains("Comet", StringComparison.Ordinal)
            && json.Contains("Down", StringComparison.Ordinal),
            json);
    }

    private static void Notes_ShouldSustainHeldKeys()
    {
        var color = new Rgba(0.33f, 0.85f, 1f, 1f);
        var anim = new AnimationSettings
        {
            ShowNotes = true,
            NoteStyle = NoteStyle.Pill,
            NoteSpeed = 180,
            NoteSize = 14,
            NoteOpacity = 0.9
        };

        Check("notas: solo Píldora y Cometa estiran la estela al mantener",
            NoteField.UsesSustain(NoteStyle.Pill)
            && NoteField.UsesSustain(NoteStyle.Comet)
            && !NoteField.UsesSustain(NoteStyle.Ring)
            && !NoteField.UsesSustain(NoteStyle.Diamond)
            && !NoteField.UsesSustain(NoteStyle.MusicNote)
            && Math.Abs(NoteField.StreamInterval - 0.12) < 1e-9,
            $"chorro={NoteField.StreamInterval:0.00}s");

        // Pulsación mantenida en Píldora: la estela nace mínima y crece desde el ancla.
        var field = new NoteField();
        var held = field.SpawnSustain(68, color, anim);
        Check("notas largas: nacen sostenidas y visibles desde el borde",
            held.IsSustain && held.IsHeld && held.SpanLength > 1 && held.HeadOffset == held.SpanLength
            && held.Opacity > 0.5f && held.Scale < 0.8f,
            $"largo={held.SpanLength:0.0} op={held.Opacity:0.00} sc={held.Scale:0.00}");

        field.Advance(0.25f, anim); // 180 × 0,25 = 45 px > estela mínima (~10,9 px)
        var mid = field.Notes[0];
        Check("notas largas: la estela crece con la pulsación",
            mid.IsHeld && Math.Abs(mid.SpanLength - 45) < 0.01
            && Math.Abs(mid.HeadOffset - 45) < 0.01
            && Math.Abs(mid.Opacity - 0.9f) < 0.001f,
            $"largo={mid.SpanLength:0.00} op={mid.Opacity:0.000}");

        field.Advance(5f, anim); // mucho más que la vida de una nota normal
        var pinned = field.Notes[0];
        Check("notas largas: mantenida se queda llena y no caduca",
            field.Notes.Count == 1 && pinned.IsHeld
            && Math.Abs(pinned.SpanLength - NoteField.BandHeight(anim)) < 0.01
            && Math.Abs(pinned.HeadOffset - NoteField.BandHeight(anim)) < 0.01
            && Math.Abs(pinned.Opacity - 0.9f) < 0.001f,
            $"n={field.Notes.Count} largo={pinned.SpanLength:0.00} op={pinned.Opacity:0.000}");

        // Al soltar ya llena: se queda en el sitio y se desvanece en ~0,25 s.
        field.ReleaseHeld(68, anim);
        var released = field.Notes[0];
        Check("notas largas: al soltar se libera y empieza a desvanecerse",
            !released.IsHeld && field.Notes.Count == 1 && released.Opacity > 0.85f,
            $"suelta={released.IsHeld} op={released.Opacity:0.000}");

        field.Advance(0.125f, anim); // mitad del desvanecido
        var fading = field.Notes[0];
        Check("notas largas: al soltar se desvanece progresivamente",
            Math.Abs(fading.HeadOffset - NoteField.BandHeight(anim)) < 0.01
            && fading.Opacity > 0.2f && fading.Opacity < 0.6f,
            $"op={fading.Opacity:0.000}");

        field.Advance(0.2f, anim); // > 0,25 s: termina
        Check("notas largas: desaparecen tras soltarlas", field.Notes.Count == 0,
            $"quedan={field.Notes.Count}");

        // Soltar pronto: avanza conservando su estela mientras se desvanece.
        var early = new NoteField();
        early.SpawnSustain(70, color, anim);
        early.Advance(0.2f, anim); // 36 px
        early.ReleaseHeld(70, anim);
        early.Advance(0.3f, anim); // 0,6 s de vida al soltar: mitad
        var taxi = early.Notes[0];
        Check("notas largas: al soltar pronto avanzan manteniendo la estela",
            Math.Abs(taxi.SpanLength - 36) < 0.01
            && Math.Abs(taxi.HeadOffset - 90) < 0.01
            && Math.Abs(taxi.Progress - 90.0 / NoteField.BandHeight(anim)) < 0.001
            && taxi.Opacity > 0.2f && taxi.Opacity < 0.6f,
            $"largo={taxi.SpanLength:0.00} cabeza={taxi.HeadOffset:0.00} op={taxi.Opacity:0.000}");

        early.Advance(0.31f, anim);
        Check("notas largas: el avance tras soltar también termina",
            early.Notes.Count == 0, $"quedan={early.Notes.Count}");

        // Desactivar las notas retira también las mantenidas.
        var off = new NoteField();
        off.SpawnSustain(68, color, anim);
        anim.ShowNotes = false;
        off.Advance(0.016f, anim);
        Check("notas largas: al desactivar las notas se retiran las mantenidas",
            off.Notes.Count == 0, $"quedan={off.Notes.Count}");
    }

    private static void Notes_ShouldAllowCustomBandHeight()
    {
        var auto = new AnimationSettings { ShowNotes = true, NoteSpeed = 180, NoteBandHeight = 0 };
        var manual = new AnimationSettings { ShowNotes = true, NoteSpeed = 180, NoteBandHeight = 420 };

        Check("notas: altura automática = velocidad × 0,8",
            Math.Abs(NoteField.AutoBandHeight(auto) - 144) < 0.001
            && Math.Abs(NoteField.BandHeight(auto) - 144) < 0.001,
            $"{NoteField.BandHeight(auto):0.00}");

        Check("notas: altura manual fija el área y la vida = altura / velocidad",
            Math.Abs(NoteField.BandHeight(manual) - 420) < 0.001
            && Math.Abs(NoteField.Lifetime(manual) - 420.0 / 180.0) < 0.001,
            $"franja={NoteField.BandHeight(manual):0.00} vida={NoteField.Lifetime(manual):0.000}");

        var tiny = new AnimationSettings { ShowNotes = true, NoteBandHeight = 10 };
        var huge = new AnimationSettings { ShowNotes = true, NoteBandHeight = 9000 };
        var nan = new AnimationSettings { ShowNotes = true, NoteSpeed = 600, NoteBandHeight = double.NaN };
        Check("notas: la altura manual respeta 96–600 px y NaN vuelve a automática",
            Math.Abs(NoteField.BandHeight(tiny) - NoteField.MinManualBand) < 0.001
            && Math.Abs(NoteField.BandHeight(huge) - NoteField.MaxManualBand) < 0.001
            && Math.Abs(NoteField.BandHeight(nan) - NoteField.MaxBand) < 0.001,
            $"mín={NoteField.BandHeight(tiny)} máx={NoteField.BandHeight(huge)} nan={NoteField.BandHeight(nan)}");

        // Una nota larga mantenida crece hasta la altura manual, no solo hasta la automática.
        var field = new NoteField();
        var held = field.SpawnSustain(68, new Rgba(0.33f, 0.85f, 1f, 1f), manual);
        field.Advance(3f, manual); // 540 px > 420: tope en la altura manual
        var full = field.Notes[0];
        Check("notas largas: la estela se detiene en la altura manual",
            held.IsHeld && Math.Abs(full.SpanLength - 420) < 0.01 && Math.Abs(full.HeadOffset - 420) < 0.01,
            $"largo={full.SpanLength:0.00}");

        // Viaja en el JSON del perfil.
        var profile = new OverlayProfile { Animation = manual };
        var json = JsonSerializer.Serialize(profile, Json.Options);
        var back = JsonSerializer.Deserialize<OverlayProfile>(json, Json.Options)!;
        Check("notas: la altura del área viaja en el JSON",
            Math.Abs(back.Animation.NoteBandHeight - 420) < 0.001
            && json.Contains("NoteBandHeight", StringComparison.Ordinal),
            back.Animation.NoteBandHeight.ToString("0"));

        // Saneado al cargar un perfil.
        var store = new ProfileStore(Path.Combine(Path.GetTempPath(), "KeyOverlaySmoke_" + Guid.NewGuid().ToString("N")));
        try
        {
            store.Save(new OverlayProfile { Name = "big", Animation = new AnimationSettings { NoteBandHeight = 5000 } });
            var bigBack = store.Load("big");
            Check("notas: al cargar se limita la altura manual al máximo",
                bigBack is not null && Math.Abs(bigBack.Animation.NoteBandHeight - NoteField.MaxManualBand) < 0.001,
                $"{bigBack?.Animation.NoteBandHeight}");

            store.Save(new OverlayProfile { Name = "neg", Animation = new AnimationSettings { NoteBandHeight = -20 } });
            var negBack = store.Load("neg");
            Check("notas: un valor negativo vuelve a automática",
                negBack is not null && negBack.Animation.NoteBandHeight == 0,
                $"{negBack?.Animation.NoteBandHeight}");
        }
        finally
        {
            try { Directory.Delete(store.Root, recursive: true); } catch (IOException) { }
        }
    }

    // ---------------------------------------------------------------- puente de combo (FNF)

    private static void Combo_ShouldParseTolerantSnapshot()
    {
        const string full = """
        {
          "engine": "psych", "session": "s-1", "song": "Bopeebo",
          "seq": 7, "combo": 12, "maxCombo": 18, "misses": 2,
          "score": 12345678901, "accuracy": 0.965, "hits": 14,
          "ghostTaps": 1, "sustainDrops": 0, "updatedAt": "2026-12-24T10:00:00Z",
          "extra": { "ignored": true }
        }
        """;

        bool ok = ComboSnapshot.TryParse(full, out var s);
        Check("combo: parsea el snapshot completo",
            ok && s.Engine == "psych" && s.Session == "s-1" && s.Song == "Bopeebo",
            $"ok={ok} engine={s.Engine} session={s.Session} song={s.Song}");
        Check("combo: conserva contadores y score grande",
            s.Seq == 7 && s.Combo == 12 && s.MaxCombo == 18 && s.Misses == 2
            && s.Score == 12345678901L && s.Hits == 14 && s.GhostTaps == 1 && s.SustainDrops == 0,
            $"seq={s.Seq} combo={s.Combo} max={s.MaxCombo} misses={s.Misses} score={s.Score} hits={s.Hits}");
        Check("combo: conserva precisión y updatedAt",
            s.Accuracy is double acc && Math.Abs(acc - 0.965) < 1e-9 && s.UpdatedAt == "2026-12-24T10:00:00Z",
            $"acc={s.Accuracy} updatedAt={s.UpdatedAt}");

        const string messy = """
        { "COMBO": "9", "hits": 10.0, "misses": "2", "accuracy": "98,5%",
          "session": 42, "maxCombo": -3, "ghostTaps": null, "sustainDrops": "abc" }
        """;
        bool okMessy = ComboSnapshot.TryParse(messy, out var m);
        Check("combo: acepta números como texto, coma decimal, % y claves en mayúsculas",
            okMessy && m.Combo == 9 && m.Hits == 10 && m.Misses == 2 && m.Session == "42"
            && m.Accuracy is double a1 && Math.Abs(a1 - 0.985) < 1e-9,
            $"ok={okMessy} combo={m.Combo} hits={m.Hits} misses={m.Misses} acc={m.Accuracy} session={m.Session}");
        Check("combo: campos inválidos o ausentes caen a valores neutros",
            m.MaxCombo == 0 && m.GhostTaps == 0 && m.SustainDrops == 0 && m.Engine == "" && m.Song == "" && m.UpdatedAt == "",
            $"max={m.MaxCombo} ghost={m.GhostTaps} sustain={m.SustainDrops} engine={m.Engine}");
    }

    private static void Combo_ShouldRejectInvalidJson()
    {
        string?[] badInputs = { null, "", "   ", "{", "[]", "42", "\"texto\"", "null", "{\"combo\": }" };
        bool allRejected = badInputs.All(b => !ComboSnapshot.TryParse(b, out _) && ComboSnapshot.Parse(b) is null);
        Check("combo: rechaza texto vacío, JSON roto y raíces que no son objeto", allRejected,
            string.Join(" | ", badInputs.Select(b => b ?? "null")));
    }

    private static void Combo_ShouldTrackHitsAndMisses()
    {
        var tracker = new ComboBridgeTracker();

        var u0 = tracker.Apply(new ComboSnapshot
        {
            Engine = "psych", Session = "run-1", Song = "Bopeebo", Seq = 1
        }, 1.0);
        Check("combo: la primera instantánea inicia la sesión sin animar",
            u0.Changed && u0.SessionChanged && u0.Reaction == ComboReaction.Reset && tracker.HasData && tracker.Combo == 0,
            $"{u0.Reaction}/{u0.SessionChanged}");

        var s1 = new ComboSnapshot
        {
            Engine = "psych", Session = "run-1", Song = "Bopeebo", Seq = 2,
            Hits = 1, Combo = 1, MaxCombo = 1, Accuracy = 1.0
        };
        var u1 = tracker.Apply(s1, 1.1);
        Check("combo: un acierto dispara Hit y actualiza combo/máximo",
            u1.Changed && !u1.SessionChanged && u1.Reaction == ComboReaction.Hit && u1.HitDelta == 1
            && tracker.Combo == 1 && tracker.MaxCombo == 1 && tracker.Hits == 1,
            $"{u1.Reaction} delta={u1.HitDelta} combo={tracker.Combo}");

        var uDup = tracker.Apply(s1, 1.2);
        Check("combo: la misma instantánea no cambia nada (solo refresca actividad)",
            !uDup.Changed && uDup.Reaction == ComboReaction.None && Math.Abs(tracker.LastAcceptedAt - 1.2) < 1e-9,
            $"changed={uDup.Changed} at={tracker.LastAcceptedAt}");

        var u2 = tracker.Apply(new ComboSnapshot
        {
            Engine = "psych", Session = "run-1", Song = "Bopeebo", Seq = 3,
            Hits = 2, Combo = 2, MaxCombo = 2, Accuracy = 1.0
        }, 1.3);
        Check("combo: dos aciertos seguidos suben el combo",
            u2.Reaction == ComboReaction.Hit && tracker.Combo == 2 && tracker.MaxCombo == 2,
            $"{u2.Reaction} combo={tracker.Combo} max={tracker.MaxCombo}");

        var u3 = tracker.Apply(new ComboSnapshot
        {
            Engine = "psych", Session = "run-1", Song = "Bopeebo", Seq = 4,
            Hits = 2, Misses = 1, Combo = 0, MaxCombo = 2, Accuracy = 0.66
        }, 1.4);
        Check("combo: un fallo dispara Miss, pone el combo a 0 y conserva el máximo",
            u3.Reaction == ComboReaction.Miss && u3.MissDelta == 1 && u3.HasMiss
            && tracker.Combo == 0 && tracker.MaxCombo == 2 && tracker.Misses == 1
            && Math.Abs(tracker.Accuracy - 0.66) < 1e-9,
            $"{u3.Reaction} misses={tracker.Misses} combo={tracker.Combo} max={tracker.MaxCombo}");

        var u4 = tracker.Apply(new ComboSnapshot
        {
            Engine = "psych", Session = "run-1", Song = "Bopeebo", Seq = 5,
            Hits = 2, Misses = 1, GhostTaps = 1, Combo = 0, MaxCombo = 2, Accuracy = 0.66
        }, 1.5);
        Check("combo: una pulsación fantasma también es Miss",
            u4.Reaction == ComboReaction.Miss && u4.GhostDelta == 1 && tracker.GhostTaps == 1 && tracker.Misses == 1,
            $"{u4.Reaction} ghost={u4.GhostDelta}");

        var u5 = tracker.Apply(new ComboSnapshot
        {
            Engine = "psych", Session = "run-1", Song = "Bopeebo", Seq = 6,
            Hits = 2, Misses = 1, GhostTaps = 1, SustainDrops = 1, Combo = 0, MaxCombo = 2, Accuracy = 0.66
        }, 1.6);
        Check("combo: soltar una nota larga antes de tiempo es Miss",
            u5.Reaction == ComboReaction.Miss && u5.SustainDelta == 1 && tracker.SustainDrops == 1,
            $"{u5.Reaction} sustain={u5.SustainDelta}");

        var u6 = tracker.Apply(new ComboSnapshot
        {
            Engine = "psych", Session = "run-1", Song = "Bopeebo", Seq = 7,
            Hits = 3, Misses = 2, GhostTaps = 1, SustainDrops = 1, Combo = 1, MaxCombo = 2, Accuracy = 0.6
        }, 1.7);
        Check("combo: si en una lectura hubo acierto y fallo, Miss manda pero se informan ambos deltas",
            u6.Reaction == ComboReaction.Miss && u6.HitDelta == 1 && u6.MissDelta == 1 && tracker.Combo == 1,
            $"{u6.Reaction} hit={u6.HitDelta} miss={u6.MissDelta}");

        // Algunos motores bajan el combo sin incrementar el contador de fallos.
        tracker.Apply(new ComboSnapshot
        {
            Engine = "psych", Session = "run-1", Song = "Bopeebo", Seq = 8,
            Hits = 4, Misses = 2, GhostTaps = 1, SustainDrops = 1, Combo = 5, MaxCombo = 5, Accuracy = 0.6
        }, 1.8);
        var u8 = tracker.Apply(new ComboSnapshot
        {
            Engine = "psych", Session = "run-1", Song = "Bopeebo", Seq = 9,
            Hits = 5, Misses = 2, GhostTaps = 1, SustainDrops = 1, Combo = 1, MaxCombo = 5, Accuracy = 0.6
        }, 1.9);
        Check("combo: una caída de combo sin fallo contado dispara Miss",
            u8.Reaction == ComboReaction.Miss && !u8.HasMiss && tracker.Combo == 1 && tracker.MaxCombo == 5,
            $"{u8.Reaction} combo={tracker.Combo} max={tracker.MaxCombo}");

        var u9 = tracker.Apply(new ComboSnapshot
        {
            Engine = "psych", Session = "run-1", Song = "Bopeebo", Seq = 10,
            Hits = 5, Misses = 2, GhostTaps = 1, SustainDrops = 1, Combo = 1, MaxCombo = 5,
            Score = 500, Accuracy = 0.6, UpdatedAt = "t"
        }, 2.0);
        Check("combo: una actualización sin deltas no anima",
            u9.Changed && u9.Reaction == ComboReaction.None && tracker.Score == 500 && tracker.UpdatedAt == "t",
            $"changed={u9.Changed} reaccion={u9.Reaction}");
    }

    private static void Combo_ShouldResetOnSessionChangeAndRollback()
    {
        var tracker = new ComboBridgeTracker();
        tracker.Apply(new ComboSnapshot
        {
            Engine = "psych", Session = "s1", Song = "A", Seq = 1,
            Hits = 10, Misses = 2, Combo = 5, MaxCombo = 9, Score = 1000, Accuracy = 0.8
        }, 1.0);

        var rolled = tracker.Apply(new ComboSnapshot
        {
            Engine = "psych", Session = "s1", Song = "A", Seq = 1,
            Hits = 0, Misses = 0, Combo = 0, MaxCombo = 0, Score = 0, Accuracy = 0.0
        }, 2.0);
        Check("combo: si los contadores retroceden sin cambiar de sesión, se reinicia",
            rolled.SessionChanged && rolled.Reaction == ComboReaction.Reset && rolled.HitDelta == 0 && rolled.MissDelta == 0
            && tracker.Combo == 0 && tracker.MaxCombo == 0 && tracker.Hits == 0 && tracker.Misses == 0 && tracker.Score == 0,
            $"changed={rolled.SessionChanged} reaccion={rolled.Reaction} combo={tracker.Combo} max={tracker.MaxCombo}");

        tracker.Apply(new ComboSnapshot
        {
            Engine = "psych", Session = "s1", Song = "A", Seq = 2,
            Hits = 4, Misses = 0, Combo = 4, MaxCombo = 4
        }, 3.0);

        var newSession = tracker.Apply(new ComboSnapshot
        {
            Engine = "codename", Session = "s2", Song = "A", Seq = 1,
            Hits = 2, Misses = 1, Combo = 0, MaxCombo = 3
        }, 4.0);
        Check("combo: cambiar de sesión reinicia y adopta los valores nuevos sin animar",
            newSession.SessionChanged && newSession.Reaction == ComboReaction.Reset && newSession.HitDelta == 0
            && tracker.Engine == "codename" && tracker.Hits == 2 && tracker.Misses == 1 && tracker.MaxCombo == 3 && tracker.Combo == 0,
            $"reaccion={newSession.Reaction} engine={tracker.Engine} hits={tracker.Hits} max={tracker.MaxCombo}");

        var newSong = tracker.Apply(new ComboSnapshot
        {
            Engine = "codename", Session = "s2", Song = "B", Seq = 1,
            Hits = 1, Misses = 0, Combo = 4, MaxCombo = 4
        }, 5.0);
        Check("combo: cambiar de canción con la misma sesión también reinicia",
            newSong.SessionChanged && newSong.Reaction == ComboReaction.Reset && tracker.Song == "B" && tracker.MaxCombo == 4,
            $"reaccion={newSong.Reaction} song={tracker.Song} max={tracker.MaxCombo}");
    }

    private static void Combo_ShouldTrackActivityAndMaxCombo()
    {
        var tracker = new ComboBridgeTracker();
        Check("combo: sin datos el puente no está activo",
            !tracker.HasData && !tracker.IsActive(0) && !tracker.IsActive(100), "activo");

        tracker.Apply(new ComboSnapshot { Session = "s", Song = "x", Seq = 1 }, 10.0);
        Check("combo: activo dentro de la ventana de 3 s",
            tracker.IsActive(10.0) && tracker.IsActive(12.9) && !tracker.IsActive(13.1),
            $"12.9={tracker.IsActive(12.9)} 13.1={tracker.IsActive(13.1)}");

        tracker.Apply(new ComboSnapshot { Session = "s", Song = "x", Seq = 1 }, 12.0);
        Check("combo: una reescritura idéntica mantiene vivo el puente", tracker.IsActive(14.5),
            $"last={tracker.LastAcceptedAt}");

        tracker.Apply(new ComboSnapshot { Session = "s", Song = "x", Seq = 2, Hits = 3, Combo = 4, MaxCombo = 0 }, 14.6);
        Check("combo: si el snapshot omite maxCombo se usa el combo actual", tracker.MaxCombo == 4,
            $"max={tracker.MaxCombo}");

        tracker.Apply(new ComboSnapshot { Session = "s", Song = "x", Seq = 3, Hits = 4, Combo = 2, MaxCombo = 0 }, 14.7);
        Check("combo: el máximo nunca baja dentro de la misma sesión",
            tracker.MaxCombo == 4 && tracker.Combo == 2, $"max={tracker.MaxCombo} combo={tracker.Combo}");

        tracker.Reset();
        Check("combo: reset limpia datos y actividad",
            !tracker.HasData && tracker.Combo == 0 && tracker.Snapshot is null && !tracker.IsActive(14.8),
            $"datos={tracker.HasData} combo={tracker.Combo}");
    }

    private static void Combo_ShouldNormalizeAccuracyAndFallback()
    {
        static double? Acc(string json) => ComboSnapshot.Parse("{\"accuracy\":" + json + "}")?.Accuracy;
        static bool Near(double? actual, double expected) =>
            actual is double d && Math.Abs(d - expected) < 1e-9;

        Check("combo: precisión como fracción (0..1) se conserva",
            Near(Acc("0.75"), 0.75), Acc("0.75")?.ToString());
        Check("combo: precisión como porcentaje (0..100) se normaliza",
            Near(Acc("95.5"), 0.955) && Near(Acc("\"100\""), 1.0),
            $"{Acc("95.5")} / {Acc("\"100\"")}");
        Check("combo: precisión con coma decimal y %",
            Near(Acc("\"87,25%\""), 0.8725), Acc("\"87,25%\"")?.ToString());
        Check("combo: precisión fuera de rango se limita a 0..1",
            Near(Acc("250"), 1.0) && Near(Acc("-5"), 0.0),
            $"{Acc("250")} / {Acc("-5")}");
        Check("combo: precisión ausente o nula queda en null (no en 0)",
            Acc("null") is null && ComboSnapshot.Parse("{}")?.Accuracy is null,
            $"{Acc("null")} / {ComboSnapshot.Parse("{}")?.Accuracy}");
        Check("combo: precisión con texto ilegible queda en null",
            Acc("\"abc\"") is null && Acc("true") is null,
            $"{Acc("\"abc\"")} / {Acc("true")}");

        var tracker = new ComboBridgeTracker();
        tracker.Apply(new ComboSnapshot { Session = "s", Seq = 1, Hits = 3, Misses = 1, Combo = 2, MaxCombo = 2 }, 1.0);
        Check("combo: sin precisión en el snapshot se estima hits / (hits + misses)",
            Math.Abs(tracker.Accuracy - 0.75) < 1e-9, $"{tracker.Accuracy}");

        tracker.Apply(new ComboSnapshot { Session = "s", Seq = 2, Hits = 0, Misses = 0, Combo = 0 }, 2.0);
        Check("combo: sin aciertos ni fallos la estimación es 0",
            tracker.Accuracy == 0, $"{tracker.Accuracy}");

        tracker.Apply(new ComboSnapshot { Session = "s", Seq = 3, Hits = 0, Misses = 0, Combo = 0, Accuracy = 0.83 }, 3.0);
        Check("combo: si el snapshot trae precisión, manda sobre la estimación",
            Math.Abs(tracker.Accuracy - 0.83) < 1e-9, $"{tracker.Accuracy}");
    }

    private static void Combo_ShouldNormalizeHudSettings()
    {
        var profile = FactoryPresets.Dfjk();
        profile.Animation.ComboHud = new ComboHudSettings
        {
            Enabled = true,
            X = 120,
            Y = 30,
            Size = 72,
            Color = "#FFFF8800",
            Opacity = 0.8
        };

        var json = JsonSerializer.Serialize(profile, Json.Options);
        var back = JsonSerializer.Deserialize<OverlayProfile>(json, Json.Options);
        var roundHud = back?.Animation.ComboHud;
        Check("combo: los ajustes del HUD viajan en el JSON del perfil",
            roundHud is not null && json.Contains("ComboHud", StringComparison.Ordinal)
            && roundHud.Enabled && Math.Abs(roundHud.X - 120) < 0.001 && Math.Abs(roundHud.Y - 30) < 0.001
            && Math.Abs(roundHud.Size - 72) < 0.001 && roundHud.Color == "#FFFF8800"
            && Math.Abs(roundHud.Opacity - 0.8) < 0.001,
            roundHud is null ? "null" : $"x={roundHud.X} y={roundHud.Y} size={roundHud.Size} color={roundHud.Color} op={roundHud.Opacity}");

        const string legacyJson = """
        { "Version": 1, "Name": "Legacy", "Keys": [], "Animation": { "Mode": "PulseGlow", "TargetFps": 120 } }
        """;
        var legacy = JsonSerializer.Deserialize<OverlayProfile>(legacyJson, Json.Options);
        var hud = legacy?.Animation.ComboHud;
        Check("combo: un perfil antiguo recibe el HUD desactivado y con valores por defecto",
            hud is not null && !hud.Enabled && Math.Abs(hud.Size - ComboHudSettings.DefaultSize) < 0.001
            && hud.Color == ComboHudSettings.DefaultColor && Math.Abs(hud.Opacity - 1.0) < 0.001
            && hud.X == 0 && hud.Y == 0,
            hud is null ? "null" : $"size={hud.Size} color={hud.Color}");

        var store = new ProfileStore(Path.Combine(Path.GetTempPath(), "KeyOverlaySmoke_" + Guid.NewGuid().ToString("N")));
        try
        {
            var dirty = FactoryPresets.Dfjk();
            dirty.Name = "dirtyCombo";
            dirty.Animation.ComboHud = new ComboHudSettings
            {
                Enabled = true,
                X = -50,
                Y = 99999,
                Size = 999,
                Color = "no-es-color",
                Opacity = 9
            };
            store.Save(dirty);
            var fixedProfile = store.Load("dirtyCombo");
            var fixedHud = fixedProfile?.Animation.ComboHud;
            Check("combo: al cargar se sanean tamaño, opacidad, color y posición",
                fixedHud is not null && Math.Abs(fixedHud.X) < 0.001
                && Math.Abs(fixedHud.Y - ComboHudSettings.MaxCoordinate) < 0.001
                && Math.Abs(fixedHud.Size - ComboHudSettings.MaxSize) < 0.001
                && fixedHud.Color == ComboHudSettings.DefaultColor
                && Math.Abs(fixedHud.Opacity - ComboHudSettings.MaxOpacity) < 0.001,
                fixedHud is null ? "null" : $"x={fixedHud.X} y={fixedHud.Y} size={fixedHud.Size} color={fixedHud.Color} op={fixedHud.Opacity}");

            var mini = FactoryPresets.Dfjk();
            mini.Name = "tinyCombo";
            mini.Animation.ComboHud = new ComboHudSettings { Size = 1, Opacity = 0.001 };
            store.Save(mini);
            var tinyHud = store.Load("tinyCombo")?.Animation.ComboHud;
            Check("combo: al cargar se respetan los mínimos de tamaño y opacidad",
                tinyHud is not null && Math.Abs(tinyHud.Size - ComboHudSettings.MinSize) < 0.001
                && Math.Abs(tinyHud.Opacity - ComboHudSettings.MinOpacity) < 0.001,
                tinyHud is null ? "null" : $"size={tinyHud.Size} op={tinyHud.Opacity}");

            string nullComboJson = legacyJson
                .Replace("\"Legacy\"", "\"nullCombo\"")
                .Replace("\"Animation\": {", "\"Animation\": { \"ComboHud\": null,");
            File.WriteAllText(store.PathFor("nullCombo"), nullComboJson);
            var nullBack = store.Load("nullCombo");
            Check("combo: un ComboHud null en disco no rompe la carga",
                nullBack is not null && nullBack.Animation.ComboHud is not null && !nullBack.Animation.ComboHud.Enabled,
                nullBack?.Animation.ComboHud is null ? "null" : "ok");
        }
        finally
        {
            try { Directory.Delete(store.Root, recursive: true); } catch (IOException) { }
        }
    }

    private static void Combo_ShouldMigratePartSettings()
    {
        var store = new ProfileStore(Path.Combine(Path.GetTempPath(), "KeyOverlaySmoke_" + Guid.NewGuid().ToString("N")));
        try
        {
            // Perfil anterior al HUD por partes: un solo Color para todo el widget.
            const string legacyOrange = """
            { "Version": 1, "Name": "legacyOrange", "Keys": [], "Animation": { "ComboHud": { "Enabled": true, "Color": "#FFFF8800" } } }
            """;
            File.WriteAllText(store.PathFor("legacyOrange"), legacyOrange);
            var orange = store.Load("legacyOrange")?.Animation.ComboHud;
            Check("combo: un perfil antiguo hereda su color único en número, estadísticas y MISS",
                orange is not null
                && orange.Number.Color == "#FFFF8800"
                && orange.Stats.Color == "#FFFF8800"
                && orange.Miss.Color == "#FFFF8800",
                orange is null ? "null" : $"num={orange.Number.Color} stats={orange.Stats.Color} miss={orange.Miss.Color}");

            const string legacyWhite = """
            { "Version": 1, "Name": "legacyWhite", "Keys": [], "Animation": { "ComboHud": { "Enabled": true } } }
            """;
            File.WriteAllText(store.PathFor("legacyWhite"), legacyWhite);
            var white = store.Load("legacyWhite")?.Animation.ComboHud;
            Check("combo: con el color por defecto, el MISS migra en rojo y el resto hereda el blanco",
                white is not null
                && white.Number.Color == ComboHudSettings.DefaultColor
                && white.Stats.Color == ComboHudSettings.DefaultColor
                && white.Miss.Color == "#FFFF4D5E",
                white is null ? "null" : $"num={white.Number.Color} miss={white.Miss.Color}");

            Check("combo: las partes migradas arrancan con pulso e intensidad por defecto",
                white is not null
                && white.Number.Style == ComboAnimationStyle.Pulse
                && white.Stats.Style == ComboAnimationStyle.Pulse
                && white.Miss.Style == ComboAnimationStyle.Pulse
                && Math.Abs(white.Number.Intensity - ComboPartSettings.DefaultIntensity) < 0.001,
                white is null ? "null" : $"{white.Number.Style}/{white.Number.Intensity}");

            // Perfil ya con partes: cada una conserva lo suyo al ir y volver del disco.
            var parts = FactoryPresets.Dfjk();
            parts.Name = "parts";
            parts.Animation.ComboHud = new ComboHudSettings
            {
                Enabled = true,
                Color = "#FF00FF00",
                Number = new ComboPartSettings { Style = ComboAnimationStyle.Pop, Intensity = 0.9, Color = "#FF00FF00" },
                Stats = new ComboPartSettings { Style = ComboAnimationStyle.Slide, Intensity = 0.3 },
                Miss = new ComboPartSettings { Style = ComboAnimationStyle.Burn, Intensity = 0.5, Color = "#FFFFAA00" }
            };
            store.Save(parts);
            var back = store.Load("parts")?.Animation.ComboHud;
            Check("combo: las tres partes sobreviven al guardado y a la carga",
                back is not null
                && back.Number.Style == ComboAnimationStyle.Pop && Math.Abs(back.Number.Intensity - 0.9) < 0.001
                && back.Number.Color == "#FF00FF00"
                && back.Stats.Style == ComboAnimationStyle.Slide && back.Stats.Color is null
                && back.Miss.Style == ComboAnimationStyle.Burn && back.Miss.Color == "#FFFFAA00",
                back is null ? "null" : $"num={back.Number.Style} stats={back.Stats.Style} miss={back.Miss.Style}");

            // Valores fuera de rango o ilegibles se sanean sin perder el resto.
            var bad = FactoryPresets.Dfjk();
            bad.Name = "badParts";
            bad.Animation.ComboHud = new ComboHudSettings
            {
                Number = new ComboPartSettings { Intensity = 7, Color = "#FF102030" },
                Stats = new ComboPartSettings { Intensity = -3, Color = "no-es-color" },
                Miss = new ComboPartSettings { Intensity = 0.4, Color = "no-es-color" }
            };
            store.Save(bad);
            var fixedParts = store.Load("badParts")?.Animation.ComboHud;
            Check("combo: la intensidad se recorta y un color ilegible se descarta o cae en el rojo del MISS",
                fixedParts is not null
                && Math.Abs(fixedParts.Number.Intensity - ComboPartSettings.MaxIntensity) < 0.001
                && fixedParts.Number.Color == "#FF102030"
                && Math.Abs(fixedParts.Stats.Intensity - ComboPartSettings.MinIntensity) < 0.001
                && fixedParts.Stats.Color is null
                && Math.Abs(fixedParts.Miss.Intensity - 0.4) < 0.001
                && fixedParts.Miss.Color == "#FFFF4D5E",
                fixedParts is null ? "null" : $"num={fixedParts.Number.Intensity} stats={fixedParts.Stats.Intensity} miss={fixedParts.Miss.Color}");
        }
        finally
        {
            try { Directory.Delete(store.Root, recursive: true); } catch (IOException) { }
        }
    }

    private static void Combo_ShouldResolveBridgeFileAndSettingsPath()
    {
        string defaultPath = ComboBridgeFile.DefaultPath;
        Check("combo: ruta por defecto en %APPDATA%\\KeyOverlay\\combo-bridge.json",
            Path.IsPathRooted(defaultPath)
            && defaultPath.EndsWith(Path.Combine("KeyOverlay", "combo-bridge.json"), StringComparison.OrdinalIgnoreCase),
            defaultPath);

        Check("combo: ruta vacía, nula o inválida cae en la de por defecto",
            ComboBridgeFile.ResolvePath(null) == defaultPath
            && ComboBridgeFile.ResolvePath("   ") == defaultPath
            && ComboBridgeFile.ResolvePath("C:\\bad\0path") == defaultPath,
            $"{ComboBridgeFile.ResolvePath(null)} | {ComboBridgeFile.ResolvePath("C:\\bad\0path")}");

        string custom = ComboBridgeFile.ResolvePath("relative\\combo.json");
        Check("combo: una ruta relativa se convierte en absoluta",
            Path.IsPathRooted(custom) && custom.EndsWith("combo.json", StringComparison.OrdinalIgnoreCase),
            custom);

        string? expanded = ComboBridgeFile.ResolvePath("%TEMP%\\ko-bridge-test.json");
        string expected = Path.Combine(Path.GetTempPath(), "ko-bridge-test.json");
        Check("combo: las variables de entorno se expanden en la ruta",
            expanded is not null && string.Equals(expanded, expected, StringComparison.OrdinalIgnoreCase),
            $"{expanded} vs {expected}");

        var store = new ProfileStore(Path.Combine(Path.GetTempPath(), "KeyOverlaySmoke_" + Guid.NewGuid().ToString("N")));
        try
        {
            store.SaveSettings(new AppSettings { ComboBridgePath = "  C:\\juego\\combo.json  " });
            var loaded = store.LoadSettings();
            Check("combo: la ruta del puente se guarda en settings.json y se recorta",
                loaded.ComboBridgePath == "C:\\juego\\combo.json", loaded.ComboBridgePath ?? "null");

            store.SaveSettings(new AppSettings { ComboBridgePath = "   " });
            var blank = store.LoadSettings();
            Check("combo: una ruta en blanco se guarda como null (usa la de por defecto)",
                blank.ComboBridgePath is null, blank.ComboBridgePath ?? "null");
        }
        finally
        {
            try { Directory.Delete(store.Root, recursive: true); } catch (IOException) { }
        }
    }

    // ---------------------------------------------------------------- scripts e instalación

    private static void Combo_ShouldBuildScriptsAndDetectEngine()
    {
        const string bridge = @"C:\Users\Edwin\AppData\Roaming\KeyOverlay\combo-bridge.json";

        foreach (var engine in new[] { BridgeEngine.Psych, BridgeEngine.Codename, BridgeEngine.VSlice })
        {
            string script = BridgeScripts.Build(engine, bridge);
            string name = BridgeScripts.DisplayNameFor(engine);

            Check($"combo: la plantilla de {name} no deja el marcador de ruta",
                !script.Contains(BridgeScripts.PathPlaceholder, StringComparison.Ordinal)
                && script.Contains("KeyOverlay", StringComparison.OrdinalIgnoreCase),
                script.Length.ToString());

            // Codename y V-Slice reciben la ruta con barras normales: Haxe y el
            // sandbox de V-Slice no admiten los escapes de las barras invertidas.
            string expected = engine is BridgeEngine.VSlice or BridgeEngine.Codename
                ? bridge.Replace('\\', '/')
                : bridge;

            Check($"combo: la plantilla de {name} escribe en el archivo del puente",
                script.Contains(expected, StringComparison.Ordinal),
                script[..Math.Min(80, script.Length)]);
        }

        string vslice = BridgeScripts.Build(BridgeEngine.VSlice, @"C:\juego\mods\x\puente.json");
        Check("combo: V-Slice recibe la ruta con barras normales",
            vslice.Contains("C:/juego/mods/x/puente.json", StringComparison.Ordinal),
            vslice[..Math.Min(120, vslice.Length)]);

        string codenameScript = BridgeScripts.Build(BridgeEngine.Codename, @"C:\Users\Edwin\AppData\Roaming\KeyOverlay\combo-bridge.json");
        Check("combo: Codename recibe barras normales (Haxe rechaza escapes como \\U)",
            codenameScript.Contains("C:/Users/Edwin/AppData/Roaming/KeyOverlay/combo-bridge.json", StringComparison.Ordinal)
            && !codenameScript.Contains(@"C:\Users", StringComparison.Ordinal),
            codenameScript[..Math.Min(160, codenameScript.Length)]);

        // El id de sesión debe ser siempre positivo: con milisegundos la
        // conversión a Int desbordaba y salía un número negativo.
        Check("combo: el id de sesión de Codename cabe en un Int positivo",
            codenameScript.Contains("var seconds:Int = Std.int(Date.now().getTime() / 1000);", StringComparison.Ordinal)
            && codenameScript.Contains("if (seconds < 0) seconds = -seconds;", StringComparison.Ordinal)
            && !codenameScript.Contains("Math.round(Date.now().getTime())", StringComparison.Ordinal),
            codenameScript.Length.ToString());

        Check("combo: cada motor tiene nombre de archivo y extensión propios",
            BridgeScripts.FileNameFor(BridgeEngine.Psych).EndsWith(".lua", StringComparison.Ordinal)
            && BridgeScripts.FileNameFor(BridgeEngine.Codename).EndsWith(".hx", StringComparison.Ordinal)
            && BridgeScripts.FileNameFor(BridgeEngine.VSlice).EndsWith(".hxc", StringComparison.Ordinal),
            $"{BridgeScripts.FileNameFor(BridgeEngine.Psych)} | {BridgeScripts.FileNameFor(BridgeEngine.VSlice)}");

        Check("combo: detección de motor por nombre del ejecutable",
            FnfGameInstaller.GuessEngine("PsychEngine", null) == BridgeEngine.Psych
            && FnfGameInstaller.GuessEngine("CodenameEngine", null) == BridgeEngine.Codename
            && FnfGameInstaller.GuessEngine("Funkin", null) == BridgeEngine.VSlice
            && FnfGameInstaller.GuessEngine("notepad", null) == BridgeEngine.Unknown,
            FnfGameInstaller.GuessEngine("PsychEngine", null).ToString());

        var psych = new FnfGame
        {
            ProcessName = "PsychEngine.exe",
            GameDirectory = @"C:\juegos\psych",
            Engine = BridgeEngine.Psych
        };
        var vslite = new FnfGame
        {
            ProcessName = "Funkin.exe",
            GameDirectory = @"C:\juegos\vslice",
            Engine = BridgeEngine.VSlice
        };

        Check("combo: Psych y Codename escriben el puente en %APPDATA%",
            string.Equals(FnfGameInstaller.BridgePathFor(psych), ComboBridgeFile.DefaultPath, StringComparison.OrdinalIgnoreCase),
            FnfGameInstaller.BridgePathFor(psych));

        Check("combo: V-Slice escribe el puente dentro del juego",
            FnfGameInstaller.BridgePathFor(vslite).StartsWith(@"C:\juegos\vslice", StringComparison.OrdinalIgnoreCase)
            && FnfGameInstaller.BridgePathFor(vslite).EndsWith("keyoverlay-bridge.json", StringComparison.OrdinalIgnoreCase),
            FnfGameInstaller.BridgePathFor(vslite));

        Check("combo: los archivos previstos van a la carpeta propia del mod",
            FnfGameInstaller.PlannedFiles(psych).All(p => p.Contains(Path.Combine("mods", "KeyOverlayBridge"), StringComparison.OrdinalIgnoreCase))
            && FnfGameInstaller.PlannedFiles(psych).Count == 2
            && FnfGameInstaller.PlannedFiles(psych).Any(p => p.EndsWith("pack.json", StringComparison.OrdinalIgnoreCase)),
            string.Join(" | ", FnfGameInstaller.PlannedFiles(psych)));

        var codename = new FnfGame
        {
            ProcessName = "CodenameEngine.exe",
            GameDirectory = Path.Combine(Path.GetTempPath(), "ko-codename-" + Guid.NewGuid().ToString("N")),
            Engine = BridgeEngine.Codename
        };

        Check("combo: Codename cae en mods/KeyOverlayBridge si no hay mod activo",
            FnfGameInstaller.ModDirectoryFor(codename)
                .EndsWith(Path.Combine("mods", "KeyOverlayBridge"), StringComparison.OrdinalIgnoreCase),
            FnfGameInstaller.ModDirectoryFor(codename));

        Check("combo: Codename planifica el adaptador y el global del mod",
            FnfGameInstaller.PlannedFiles(codename).Count == 2
            && FnfGameInstaller.PlannedFiles(codename)
                .Any(p => p.EndsWith(Path.Combine("data", "scripts", "KeyOverlayBridge.hx"), StringComparison.OrdinalIgnoreCase))
            && FnfGameInstaller.PlannedFiles(codename)
                .Any(p => p.EndsWith(Path.Combine("data", "global.hx"), StringComparison.OrdinalIgnoreCase)),
            string.Join(" | ", FnfGameInstaller.PlannedFiles(codename)));

        // Un mod cargado por autoload.txt manda sobre la carpeta propia.
        string gameDir = codename.GameDirectory;
        try
        {
            string modDir = Path.Combine(gameDir, "mods", "mi-mod");
            Directory.CreateDirectory(Path.Combine(modDir, "data"));

            // global.hx previo del mod y un resto de la instalación antigua.
            string globalPath = Path.Combine(modDir, "data", "global.hx");
            File.WriteAllText(globalPath, "import funkin.backend.MusicBeatState;\n\nvar saludo = 'hola';\n");

            string staleDir = Path.Combine(modDir, "data", "globals");
            Directory.CreateDirectory(staleDir);
            string stalePath = Path.Combine(staleDir, "KeyOverlayBridge.hx");
            File.WriteAllText(stalePath, "-- resto viejo\n");

            File.WriteAllText(Path.Combine(gameDir, "mods", "autoload.txt"), "mi-mod\n");

            var loaded = codename with { };
            Check("combo: Codename instala en el mod indicado por autoload.txt",
                FnfGameInstaller.PlannedFiles(loaded)[0]
                    .EndsWith(Path.Combine("mods", "mi-mod", "data", "scripts", "KeyOverlayBridge.hx"), StringComparison.OrdinalIgnoreCase),
                string.Join(" | ", FnfGameInstaller.PlannedFiles(loaded)));

            var install = FnfGameInstaller.Install(loaded);

            string scriptPath = Path.Combine(modDir, "data", "scripts", "KeyOverlayBridge.hx");
            string backupPath = CodenameHook.BackupPathFor(globalPath);
            string globalNow = File.Exists(globalPath) ? File.ReadAllText(globalPath) : "";

            Check("combo: la instalación en Codename escribe el adaptador y deja la ruta del puente",
                install.Ok
                && File.Exists(scriptPath)
                && string.Equals(install.BridgePath, ComboBridgeFile.DefaultPath, StringComparison.OrdinalIgnoreCase),
                install.Ok ? string.Join(" | ", install.Files) : install.Error);

            Check("combo: Codename deja el bloque delimitado en global.hx sin romper el mod",
                CodenameHook.HasBlock(globalNow)
                && globalNow.Contains("var saludo = 'hola';", StringComparison.Ordinal)
                && globalNow.Contains("import funkin.backend.scripting.Script;", StringComparison.Ordinal),
                globalNow.Length.ToString());

            Check("combo: Codename guarda la copia del global solo una vez",
                File.Exists(backupPath)
                && File.ReadAllText(backupPath).Contains("var saludo = 'hola';", StringComparison.Ordinal)
                && !File.ReadAllText(backupPath).Contains(FnfGameInstaller.MarkBegin, StringComparison.Ordinal),
                backupPath);

            Check("combo: Codename borra los restos de data/globals",
                !File.Exists(stalePath),
                stalePath);

            // Reparar sin cambios no debe tocar nada.
            var again = FnfGameInstaller.Install(loaded, repair: true);
            Check("combo: reparar una instalación completa no cambia archivos",
                again.Ok && again.Files.Count == 0,
                again.Ok ? again.Files.Count.ToString() : again.Error);

            // Si el mod se actualiza y se lleva el bloque, la reparación lo devuelve.
            File.WriteAllText(globalPath, "import funkin.backend.MusicBeatState;\n\nvar saludo = 'hola';\n");
            File.Delete(scriptPath);

            var repair = FnfGameInstaller.Install(loaded, repair: true);
            string repaired = File.Exists(globalPath) ? File.ReadAllText(globalPath) : "";

            Check("combo: reparar recupera el adaptador y el bloque perdidos",
                repair.Ok
                && File.Exists(scriptPath)
                && CodenameHook.HasBlock(repaired)
                && repaired.Contains("var saludo = 'hola';", StringComparison.Ordinal),
                repair.Ok ? string.Join(" | ", repair.Files) : repair.Error);

            Check("combo: la reparación no sobrescribe la copia de seguridad original",
                File.Exists(backupPath)
                && !File.ReadAllText(backupPath).Contains(FnfGameInstaller.MarkBegin, StringComparison.Ordinal),
                backupPath);

            // Quitar el bloque deja el mod como estaba.
            string beforeRemove = File.ReadAllText(globalPath);
            bool removed = CodenameHook.Uninstall(modDir);
            string afterRemove = File.Exists(globalPath) ? File.ReadAllText(globalPath) : "";
            string original = File.ReadAllText(backupPath);

            Check("combo: quitar el bloque devuelve el global a su contenido original",
                removed && !CodenameHook.HasBlock(afterRemove) && afterRemove == original,
                afterRemove.Length.ToString());

            Check("combo: quitar el bloque no decodifica ni altera el archivo previo",
                beforeRemove != afterRemove && !afterRemove.Contains("KeyOverlayBridge", StringComparison.Ordinal),
                afterRemove.Length.ToString());
        }
        finally
        {
            try { Directory.Delete(gameDir, recursive: true); } catch (IOException) { }
        }

        Check("combo: V-Slice prevé también su _polymod_meta.json",
            FnfGameInstaller.PlannedFiles(vslite).Count == 2
            && FnfGameInstaller.PlannedFiles(vslite).Any(p => p.EndsWith("_polymod_meta.json", StringComparison.OrdinalIgnoreCase)),
            string.Join(" | ", FnfGameInstaller.PlannedFiles(vslite)));

        var unknown = new FnfGame { ProcessName = "x.exe", GameDirectory = @"C:\nada", Engine = BridgeEngine.Unknown };
        Check("combo: un juego sin motor identificado no planifica archivos",
            FnfGameInstaller.PlannedFiles(unknown).Count == 0
            && !FnfGameInstaller.Install(unknown).Ok,
            FnfGameInstaller.PlannedFiles(unknown).Count.ToString());
    }

    // ---------------------------------------------------------------- color

    private static void Animator_ShouldAnimateNewModes()
    {
        var binding = new KeyBinding { VirtualKey = 68, Label = "D", Color = "#FF53D8FF" };

        // Los seis motores nuevos deben reaccionar a la pulsación: si alguno
        // devolviera el estado por defecto, la tecla se vería muerta.
        foreach (var mode in new[]
                 {
                     AnimationMode.NeonEdge, AnimationMode.ImpactShake, AnimationMode.RippleFill,
                     AnimationMode.BeatFlash, AnimationMode.LightSweep, AnimationMode.HeartbeatPulse
                 })
        {
            var settings = new AnimationSettings { Mode = mode };
            var animator = new KeyAnimator(binding);
            animator.OnPress();

            var atPress = animator.Compute(settings);

            for (int i = 0; i < 30; i++) animator.Advance(1f / 120f, settings);

            var held = animator.Compute(settings);

            bool reacts = atPress.GlowIntensity > 0f
                          || atPress.RingProgress >= 0f
                          || atPress.SweepProgress >= 0f
                          || atPress.FillLevel > 0f
                          || Math.Abs(atPress.Scale - 1f) > 0.001f
                          || atPress.BorderThickness > 1.5f;

            Check($"animación: {mode} reacciona a la pulsación", reacts, "estado por defecto");
            Check($"animación: {mode} sigue evolucionando al mantener",
                held.FillLevel >= 0f && !float.IsNaN(held.Scale) && !float.IsNaN(held.ShakeX),
                $"scale={held.Scale:0.000}");
        }

        // El relleno ascendente debe llenar y vaciarse, sin quedarse pegado.
        var fill = new AnimationSettings { Mode = AnimationMode.RippleFill, FillRiseSeconds = 0.1, FillFadeSeconds = 0.1 };
        var fillAnim = new KeyAnimator(binding);
        fillAnim.OnPress();
        for (int i = 0; i < 24; i++) fillAnim.Advance(1f / 120f, fill);

        float full = fillAnim.Compute(fill).FillLevel;
        fillAnim.OnRelease();
        for (int i = 0; i < 24; i++) fillAnim.Advance(1f / 120f, fill);

        float empty = fillAnim.Compute(fill).FillLevel;

        Check("relleno: sube hasta llenar", Math.Abs(full - 1f) < 0.02f, $"nivel={full:0.00}");
        Check("relleno: se vacía al soltar", empty < 0.02f, $"nivel={empty:0.00}");

        // La sacudida debe decaer hasta cero, no oscilar para siempre.
        var shake = new AnimationSettings { Mode = AnimationMode.ImpactShake, ShakeDuration = 0.5 };
        var shakeAnim = new KeyAnimator(binding);
        shakeAnim.OnPress();
        double peak = 0;
        for (int i = 0; i < 30; i++)
        {
            shakeAnim.Advance(1f / 120f, shake);
            peak = Math.Max(peak, Math.Abs(shakeAnim.Compute(shake).ShakeX));
        }

        for (int i = 0; i < 120; i++) shakeAnim.Advance(1f / 120f, shake);

        var settled = shakeAnim.Compute(shake);

        Check("sacudida: se mueve al pulsar", peak > 0.2, $"pico={peak:0.00}");
        Check("sacudida: se detiene después",
            Math.Abs(settled.ShakeX) < 0.001f && Math.Abs(settled.ShakeY) < 0.001f,
            $"x={settled.ShakeX:0.000} y={settled.ShakeY:0.000}");

        // El anillo neón debe desaparecer al terminar su duración.
        var neon = new AnimationSettings { Mode = AnimationMode.NeonEdge, NeonRingDuration = 0.2 };
        var neonAnim = new KeyAnimator(binding);
        neonAnim.OnPress();
        bool sawRing = neonAnim.Compute(neon).RingProgress >= 0f;

        for (int i = 0; i < 60; i++) neonAnim.Advance(1f / 120f, neon);

        bool ringGone = neonAnim.Compute(neon).RingProgress < 0f;

        Check("neón: el anillo aparece al pulsar", sawRing, "sin anillo");
        Check("neón: el anillo termina y se oculta", ringGone, "anillo pegado");
    }

    private static void Rgba_ShouldParseHexFormats()
    {
        bool ok6 = Rgba.TryParse("#53D8FF", out var c6);
        bool ok8 = Rgba.TryParse("#FF53D8FF", out var c8);
        bool ok3 = Rgba.TryParse("#0F0", out var c3);
        bool bad = Rgba.TryParse("naranja", out _);

        Check("rgba: acepta #RRGGBB", ok6 && Math.Abs(c6.R - 0x53 / 255f) < 0.002f,
            $"ok={ok6} r={c6.R:0.000}");
        Check("rgba: acepta #AARRGGBB", ok8 && Math.Abs(c8.A - 1f) < 0.002f, $"ok={ok8} a={c8.A:0.000}");
        Check("rgba: acepta #RGB", ok3 && Math.Abs(c3.G - 1f) < 0.002f, $"ok={ok3} g={c3.G:0.000}");
        Check("rgba: rechaza texto inválido", !bad, "aceptó 'naranja'");
    }

    private static void Hsv_ShouldConvertAndRoundTrip()
    {
        var red = HsvColor.FromRgba(new Rgba(1, 0, 0, 1));
        Check("hsv: rojo es H=0, S=1, V=1",
            Math.Abs(red.H) < 0.001 && Math.Abs(red.S - 1) < 0.001 && Math.Abs(red.V - 1) < 0.001,
            $"H={red.H:0.000} S={red.S:0.000} V={red.V:0.000}");

        var green = HsvColor.FromRgba(new Rgba(0, 1, 0, 1));
        Check("hsv: verde es H=120", Math.Abs(green.H - 120) < 0.001, $"H={green.H:0.000}");

        var blue = HsvColor.FromRgba(new Rgba(0, 0, 1, 1));
        Check("hsv: azul es H=240", Math.Abs(blue.H - 240) < 0.001, $"H={blue.H:0.000}");

        var gray = HsvColor.FromRgba(new Rgba(0.5f, 0.5f, 0.5f, 1));
        Check("hsv: gris tiene S=0",
            Math.Abs(gray.S) < 0.001 && Math.Abs(gray.V - 0.5) < 0.001,
            $"S={gray.S:0.000} V={gray.V:0.000}");

        var black = HsvColor.FromRgba(Rgba.Black);
        var white = HsvColor.FromRgba(Rgba.White);
        Check("hsv: negro V=0 y blanco V=1, S=0",
            Math.Abs(black.V) < 0.001 && Math.Abs(white.S) < 0.001 && Math.Abs(white.V - 1) < 0.001,
            $"negro V={black.V:0.000} blanco S={white.S:0.000} V={white.V:0.000}");

        var wrapped = new HsvColor(420, 1, 1);
        var negative = new HsvColor(-60, 1, 1);
        Check("hsv: normaliza el tono a [0, 360)",
            Math.Abs(wrapped.H - 60) < 0.001 && Math.Abs(negative.H - 300) < 0.001,
            $"420→{wrapped.H:0.0} -60→{negative.H:0.0}");

        bool roundTrip = true;
        string failed = "";
        foreach (var original in new[]
        {
            new Rgba(0.2f, 0.4f, 0.8f, 0.35f),
            new Rgba(0.93f, 0.17f, 0.61f, 1f),
            new Rgba(0.05f, 0.9f, 0.3f, 0.8f)
        })
        {
            var back = HsvColor.FromRgba(original).ToRgba(original.A);
            if (Math.Abs(back.R - original.R) > 0.001f
                || Math.Abs(back.G - original.G) > 0.001f
                || Math.Abs(back.B - original.B) > 0.001f
                || Math.Abs(back.A - original.A) > 0.001f)
            {
                roundTrip = false;
                failed = $"({original.R:0.00},{original.G:0.00},{original.B:0.00},{original.A:0.00})→" +
                         $"({back.R:0.000},{back.G:0.000},{back.B:0.000},{back.A:0.000})";
            }
        }

        Check("hsv: ida y vuelta conserva RGB y alfa", roundTrip, failed);
    }

    // ---------------------------------------------------------------- perfiles

    private static void Profiles_ShouldSanitizeFontNames()
    {
        var store = new ProfileStore(Path.Combine(Path.GetTempPath(), "KeyOverlaySmoke_" + Guid.NewGuid().ToString("N")));
        try
        {
            // Perfil compartido desde otro PC: nombres válidos se respetan tal cual.
            var ok = FactoryPresets.Dfjk();
            ok.Name = "fontsOk";
            ok.Animation.LabelFontFamily = "Impact";
            ok.Animation.FooterFontFamily = "  Verdana  ";
            ok.Animation.HudFontFamily = "Tahoma";
            ok.Animation.LabelFontBold = true;
            ok.Animation.FooterFontItalic = true;
            ok.Animation.HudFontBold = false;
            ok.Animation.ComboHud = new ComboHudSettings
            {
                Enabled = true,
                FontFamily = "Georgia",
                FontBold = false,
                FontItalic = true
            };
            store.Save(ok);
            var back = store.Load("fontsOk")?.Animation;
            Check("fuentes: los nombres válidos sobreviven al guardado, sin espacios sobrantes",
                back is not null
                && back.LabelFontFamily == "Impact"
                && back.FooterFontFamily == "Verdana"
                && back.HudFontFamily == "Tahoma"
                && back.ComboHud.FontFamily == "Georgia",
                back is null ? "null"
                    : $"{back.LabelFontFamily}|{back.FooterFontFamily}|{back.HudFontFamily}|{back.ComboHud.FontFamily}");

            Check("fuentes: negrita y cursiva de los cuatro grupos se conservan",
                back is not null
                && back.LabelFontBold && back.FooterFontItalic
                && !back.HudFontBold
                && !back.ComboHud.FontBold && back.ComboHud.FontItalic,
                back is null ? "null" : $"{back.LabelFontBold}/{back.FooterFontItalic}/{back.HudFontBold}");

            // Nombres imposibles: cae en «Predeterminada» (vacío) en vez de romper el dibujado.
            var bad = FactoryPresets.Dfjk();
            bad.Name = "fontsBad";
            bad.Animation.LabelFontFamily = "A\0B";
            bad.Animation.FooterFontFamily = "   ";
            bad.Animation.HudFontFamily = new string('x', 400);
            bad.Animation.ComboHud = new ComboHudSettings { FontFamily = "Mal\0Nombre" };
            store.Save(bad);
            var fixedUp = store.Load("fontsBad")?.Animation;
            Check("fuentes: un nombre con caracteres imposibles o desmesurado vuelve a «Predeterminada»",
                fixedUp is not null
                && fixedUp.LabelFontFamily == ""
                && fixedUp.FooterFontFamily == ""
                && fixedUp.HudFontFamily == ""
                && fixedUp.ComboHud.FontFamily == "",
                fixedUp is null ? "null"
                    : $"{fixedUp.LabelFontFamily.Length}|{fixedUp.FooterFontFamily.Length}|{fixedUp.HudFontFamily.Length}");

            // Un perfil antiguo no trae los campos: arranca en «Predeterminada».
            const string legacy = """
            { "Version": 1, "Name": "noFonts", "Keys": [], "Animation": { "LabelFontSize": 20 } }
            """;
            File.WriteAllText(store.PathFor("noFonts"), legacy);
            var old = store.Load("noFonts")?.Animation;
            Check("fuentes: un perfil anterior a la tipografía arranca sin fuente propia",
                old is not null
                && old.LabelFontFamily == "" && old.FooterFontFamily == ""
                && old.HudFontFamily == "" && old.ComboHud.FontFamily == "",
                old is null ? "null" : $"{old.LabelFontFamily}|{old.HudFontFamily}");
        }
        finally
        {
            try { Directory.Delete(store.Root, recursive: true); } catch (IOException) { }
        }
    }

    private static void Profiles_ShouldSanitizeHudStyleAndAlignment()
    {
        var store = new ProfileStore(Path.Combine(Path.GetTempPath(), "KeyOverlaySmoke_" + Guid.NewGuid().ToString("N")));
        try
        {
            // Una elección válida se guarda y vuelve tal cual.
            var chosen = FactoryPresets.Dfjk();
            chosen.Name = "hudChosen";
            chosen.Animation.HudStyle = HudStyle.Neon;
            chosen.Animation.HudAlignment = HudAlignment.Right;
            store.Save(chosen);
            var back = store.Load("hudChosen")?.Animation;
            Check("HUD: el aspecto y la alineación elegidos sobreviven al guardado",
                back is not null
                && back.HudStyle == HudStyle.Neon
                && back.HudAlignment == HudAlignment.Right,
                back is null ? "null" : $"{back.HudStyle}/{back.HudAlignment}");

            // Un perfil antiguo no trae los campos: caja clásica y a la izquierda.
            const string legacy = """
            { "Version": 1, "Name": "hudOld", "Keys": [], "Animation": { "LabelFontSize": 20 } }
            """;
            File.WriteAllText(store.PathFor("hudOld"), legacy);
            var old = store.Load("hudOld")?.Animation;
            Check("HUD: un perfil anterior al aspecto arranca en clásica y a la izquierda",
                old is not null
                && old.HudStyle == HudStyle.Classic
                && old.HudAlignment == HudAlignment.Left,
                old is null ? "null" : $"{old?.HudStyle}/{old?.HudAlignment}");

            // Un valor inventado en el JSON también cae en lo de siempre, sin romper.
            const string weird = """
            { "Version": 1, "Name": "hudWeird", "Keys": [],
              "Animation": { "HudStyle": 42, "HudAlignment": 99 } }
            """;
            File.WriteAllText(store.PathFor("hudWeird"), weird);
            var fixedUp = store.Load("hudWeird")?.Animation;
            Check("HUD: un valor desconocido vuelve a clásica y a la izquierda",
                fixedUp is not null
                && fixedUp.HudStyle == HudStyle.Classic
                && fixedUp.HudAlignment == HudAlignment.Left,
                fixedUp is null ? "null" : $"{fixedUp?.HudStyle}/{fixedUp?.HudAlignment}");
        }
        finally
        {
            try { Directory.Delete(store.Root, recursive: true); } catch (IOException) { }
        }
    }

    private static void Profiles_ShouldRoundTripJson()
    {
        var original = FactoryPresets.Dfjk();
        original.Animation.Mode = AnimationMode.ScalePopRipple;
        original.Animation.TargetFps = 240;
        original.Keys[0].Color = "#FF123456";

        var json = JsonSerializer.Serialize(original, Json.Options);
        var back = JsonSerializer.Deserialize<OverlayProfile>(json, Json.Options);

        Check("json: sobrevive el round-trip", back is not null, "deserializó null");
        if (back is null) return;

        Check("json: conserva nombre y teclas", back.Name == "DFJK" && back.Keys.Count == 4,
            $"{back.Name}/{back.Keys.Count}");
        Check("json: conserva el enum como texto",
            back.Animation.Mode == AnimationMode.ScalePopRipple && json.Contains("ScalePopRipple"),
            $"modo={back.Animation.Mode} texto={json.Contains("ScalePopRipple")}");
        Check("json: conserva fps y colores",
            back.Animation.TargetFps == 240 && back.Keys[0].Color == "#FF123456",
            $"fps={back.Animation.TargetFps} color={back.Keys[0].Color}");
        Check("json: serializa el atajo como texto plano",
            !json.Contains("\\u002B") || back.ResetHotkey == "Ctrl+Alt+R",
            $"hotkey={back.ResetHotkey}");
    }

    private static void Profiles_ShouldPreserveFactoryPresets()
    {
        var all = FactoryPresets.All().ToList();

        Check("presets: existen los cinco", all.Count == 5, $"{all.Count}");

        var expected = new (string Name, int Keys)[]
        {
            ("DFJK", 4), ("WASD", 4), ("ZXNM", 4), ("4K", 4), ("7K", 7)
        };

        foreach (var (name, keys) in expected)
        {
            var preset = all.FirstOrDefault(p => p.Name == name);
            Check($"presets: {name} tiene {keys} teclas", preset?.Keys.Count == keys,
                preset is null ? "no existe" : $"tiene {preset.Keys.Count}");
        }

        var wasd = all.First(p => p.Name == "WASD");
        Check("presets: WASD usa PulseGlow", wasd.Animation.Mode == AnimationMode.PulseGlow,
            $"{wasd.Animation.Mode}");
        Check("presets: el ancho de contenido cubre las teclas",
            wasd.ContentWidth >= 64 && wasd.ContentHeight > 0,
            $"{wasd.ContentWidth}x{wasd.ContentHeight}");

        var seven = all.First(p => p.Name == "7K");
        Check("presets: 7K incluye Space", seven.Keys.Any(k => k.VirtualKey == 32), "sin Space");
    }

    private static void Profiles_ShouldCloneIndependently()
    {
        var original = FactoryPresets.Dfjk();
        var copy = original.Clone();

        copy.Name = "OTRO";
        copy.Keys[0].Color = "#FFFF0000";
        copy.Animation.TargetFps = 240;

        Check("clone: no comparte el nombre", original.Name == "DFJK", original.Name);
        Check("clone: no comparte las teclas", original.Keys[0].Color == "#FF53D8FF", original.Keys[0].Color);
        Check("clone: no comparte la animación", original.Animation.TargetFps == 120,
            $"{original.Animation.TargetFps}");
    }

    // ---------------------------------------------------------------- modos de juego

    private static void GameMode_ShouldGenerateExpectedColumns()
    {
        for (int n = 1; n <= 12; n++)
        {
            var mode = FactoryPresets.GameMode(n);
            Check($"modo: {n}K tiene {n} teclas", mode.Keys.Count == n, $"tiene {mode.Keys.Count}");
            Check($"modo: {n}K se llama {n}K", mode.Name == $"{n}K", mode.Name);
        }

        // Fuera de rango se recorta en vez de fallar.
        Check("modo: 0K se recorta a 1", FactoryPresets.GameMode(0).Keys.Count == 1,
            $"{FactoryPresets.GameMode(0).Keys.Count}");
        Check("modo: 99K se recorta a 12", FactoryPresets.GameMode(99).Keys.Count == 12,
            $"{FactoryPresets.GameMode(99).Keys.Count}");

        // No debe haber VirtualKeys repetidas (el diccionario de animadores las colapsaría).
        var four = FactoryPresets.GameMode(4);
        var distinct = four.Keys.Select(k => k.VirtualKey).Distinct().Count();
        Check("modo: 4K no repite teclas", distinct == four.Keys.Count, $"{distinct}/{four.Keys.Count}");
    }

    private static void GameMode_ShouldKeepSpaceInOddModes()
    {
        foreach (int n in new[] { 1, 3, 5, 7, 9, 11 })
        {
            var odd = FactoryPresets.GameMode(n);
            bool hasSpace = odd.Keys.Any(k => k.VirtualKey == 32);
            Check($"modo: {n}K lleva Space al centro", hasSpace, "sin Space");

            if (!hasSpace) continue;

            // Space debe ocupar la columna central del layout ordenado por X.
            var ordered = odd.Keys.OrderBy(k => k.X).ToList();
            int spaceIndex = ordered.FindIndex(k => k.VirtualKey == 32);
            Check($"modo: {n}K centra Space", spaceIndex == ordered.Count / 2, $"índice={spaceIndex}");
        }

        foreach (int n in new[] { 2, 4, 6, 8, 10, 12 })
        {
            var even = FactoryPresets.GameMode(n);
            Check($"modo: {n}K no lleva Space", even.Keys.All(k => k.VirtualKey != 32), "tiene Space");
        }
    }

    private static void GameMode_ShouldBeSymmetricColors()
    {
        foreach (int n in new[] { 4, 5, 6, 7, 8 })
        {
            var keys = FactoryPresets.GameMode(n).Keys.OrderBy(k => k.X).ToList();
            bool symmetric = true;

            for (int i = 0; i < keys.Count / 2; i++)
            {
                var left = keys[i];
                var right = keys[keys.Count - 1 - i];
                if (left.Color != right.Color) { symmetric = false; break; }
            }

            Check($"modo: {n}K tiene colores simétricos", symmetric, "el eje no está espejado");
        }
    }

    // ---------------------------------------------------------------- escala

    private static void Scale_ShouldAffectContentSize()
    {
        var profile = FactoryPresets.GameMode(4);

        double baseWidth = profile.ContentWidth;
        double baseHeight = profile.ContentHeight;

        profile.KeyScale = 2.0;
        Check("escala: el doble escala duplica el ancho",
            Math.Abs(profile.ContentWidth - baseWidth * 2) <= 2, $"{profile.ContentWidth} vs {baseWidth * 2}");
        Check("escala: el doble escala duplica el alto",
            Math.Abs(profile.ContentHeight - baseHeight * 2) <= 2, $"{profile.ContentHeight} vs {baseHeight * 2}");

        profile.KeyScale = 0.5;
        Check("escala: la mitad reduce el tamaño",
            profile.ContentWidth < baseWidth && profile.ContentWidth > 0, $"{profile.ContentWidth}");

        profile.KeyScale = 0;   // inválida
        Check("escala: 0 se sanea a 1", Math.Abs(profile.ClampedScale - 1.0) < 0.001, $"{profile.ClampedScale}");

        profile.KeyScale = 99;
        Check("escala: se recorta al máximo 4x", Math.Abs(profile.ClampedScale - 4.0) < 0.001, $"{profile.ClampedScale}");

        profile.KeyScale = 1.0;
        profile.Padding = 20;
        Check("escala: el margen se suma al contenido",
            profile.ContentWidth > baseWidth, $"{profile.ContentWidth} vs {baseWidth}");
    }

    private static void Scale_ShouldNotMutateBindings()
    {
        var profile = FactoryPresets.GameMode(4);
        double originalX = profile.Keys[0].X;
        double originalWidth = profile.Keys[0].Width;

        profile.KeyScale = 3.0;
        _ = profile.ContentWidth;
        _ = profile.ContentHeight;
        profile.KeyScale = 0.5;
        _ = profile.ContentWidth;

        Check("escala: no altera la X guardada",
            Math.Abs(profile.Keys[0].X - originalX) < 0.001, $"{profile.Keys[0].X} vs {originalX}");
        Check("escala: no altera el ancho guardado",
            Math.Abs(profile.Keys[0].Width - originalWidth) < 0.001, $"{profile.Keys[0].Width} vs {originalWidth}");
    }

    private static void Canvas_ShouldOverrideContentSize()
    {
        var profile = FactoryPresets.GameMode(4);
        double contentWidth = profile.ContentWidth;

        profile.CanvasWidth = 900;
        profile.CanvasHeight = 300;

        Check("canvas: el ancho forzado manda", Math.Abs(profile.ContentWidth - 900) < 0.001,
            $"{profile.ContentWidth}");
        Check("canvas: el alto forzado manda", Math.Abs(profile.ContentHeight - 300) < 0.001,
            $"{profile.ContentHeight}");

        profile.CanvasWidth = null;
        profile.CanvasHeight = null;
        Check("canvas: al quitarlo vuelve al contenido",
            Math.Abs(profile.ContentWidth - contentWidth) < 0.001, $"{profile.ContentWidth} vs {contentWidth}");
    }

    // ---------------------------------------------------------------- migración

    private static void Migration_ShouldLoadLegacyJsonAndRoundTrip()
    {
        // JSON de la versión anterior: sin escala, margen, canvas ni tipografía/HUD.
        const string legacyJson = """
        {
          "Version": 1,
          "Name": "Legacy",
          "ResetHotkey": "Ctrl+Alt+R",
          "IgnoreHotkeyModifierKeys": true,
          "CaptureMouseButtons": true,
          "Keys": [
            { "VirtualKey": 68, "Label": "D", "Color": "#FF53D8FF", "X": 0, "Y": 0, "Width": 64, "Height": 64, "CornerRadius": 12 }
          ],
          "Animation": { "Mode": "PulseGlow", "TargetFps": 144, "BackgroundOpacity": 0.4 }
        }
        """;

        var legacy = JsonSerializer.Deserialize<OverlayProfile>(legacyJson, Json.Options);
        Check("migración: un perfil antiguo deserializa", legacy is not null, "null");
        if (legacy is null) return;

        Check("migración: la escala cae en 1.0", Math.Abs(legacy.KeyScale - 1.0) < 0.001, $"{legacy.KeyScale}");
        Check("migración: el margen cae en 0", Math.Abs(legacy.Padding) < 0.001, $"{legacy.Padding}");
        Check("migración: el canvas queda automático",
            legacy.CanvasWidth is null && legacy.CanvasHeight is null,
            $"{legacy.CanvasWidth}x{legacy.CanvasHeight}");
        Check("migración: la opacidad del HUD cae en 1",
            Math.Abs(legacy.Animation.HudOpacity - 1.0) < 0.001, $"{legacy.Animation.HudOpacity}");
        Check("migración: conserva el modo y los FPS",
            legacy.Animation.Mode == AnimationMode.PulseGlow && legacy.Animation.TargetFps == 144,
            $"{legacy.Animation.Mode}/{legacy.Animation.TargetFps}");
        Check("migración: el tamaño de contenido sigue siendo válido",
            legacy.ContentWidth >= 64 && legacy.ContentHeight >= 64,
            $"{legacy.ContentWidth}x{legacy.ContentHeight}");

        // Round-trip completo con TODOS los campos nuevos puestos.
        var profile = FactoryPresets.GameMode(7);
        profile.KeyScale = 1.75;
        profile.Padding = 14;
        profile.CanvasWidth = 840;
        profile.CanvasHeight = 260;
        profile.Animation.HudOpacity = 0.6;
        profile.Animation.LabelColor = "#FF00FF00";

        var json = JsonSerializer.Serialize(profile, Json.Options);
        var back = JsonSerializer.Deserialize<OverlayProfile>(json, Json.Options);

        Check("migración: el round-trip conserva la escala",
            back is not null && Math.Abs(back.KeyScale - 1.75) < 0.001, $"{back?.KeyScale}");
        Check("migración: el round-trip conserva el margen",
            back is not null && Math.Abs(back.Padding - 14) < 0.001, $"{back?.Padding}");
        Check("migración: el round-trip conserva el canvas",
            back is not null && back.CanvasWidth == 840 && back.CanvasHeight == 260,
            $"{back?.CanvasWidth}x{back?.CanvasHeight}");
        Check("migración: el round-trip conserva la opacidad del HUD",
            back is not null && Math.Abs(back.Animation.HudOpacity - 0.6) < 0.001,
            $"{back?.Animation.HudOpacity}");
        Check("migración: el round-trip conserva el color de etiqueta",
            back is not null && back.Animation.LabelColor == "#FF00FF00", back?.Animation.LabelColor);

        // Normalización de un perfil corrupto.
        var store = new ProfileStore(Path.Combine(Path.GetTempPath(), "KeyOverlaySmoke_" + Guid.NewGuid().ToString("N")));
        try
        {
            var dirty = FactoryPresets.GameMode(4);
            dirty.Keys.Add(new KeyBinding { VirtualKey = dirty.Keys[0].VirtualKey, Color = "" });  // duplicada
            dirty.Keys.Add(new KeyBinding { VirtualKey = 0 });                                      // inválida
            dirty.Keys[0].Width = -5;
            dirty.Keys[0].Color = "";
            dirty.KeyScale = 0;
            dirty.Name = "dirty";

            store.Save(dirty);
            var reloaded = store.Load("dirty");

            Check("migración: se descartan teclas duplicadas e inválidas",
                reloaded is not null && reloaded.Keys.Count == 4, $"{reloaded?.Keys.Count}");
            Check("migración: se repara el ancho negativo",
                reloaded is not null && reloaded.Keys[0].Width > 0, $"{reloaded?.Keys[0].Width}");
            Check("migración: se repara un color vacío",
                reloaded is not null && !string.IsNullOrWhiteSpace(reloaded.Keys[0].Color),
                reloaded?.Keys[0].Color);
            Check("migración: una escala inválida sigue siendo usable",
                reloaded is not null && reloaded.ClampedScale >= 0.25, $"{reloaded?.ClampedScale}");
        }
        finally
        {
            try { Directory.Delete(store.Root, recursive: true); } catch (IOException) { }
        }
    }

    // ---------------------------------------------------------------- aviso de hitos (toast)

    private static void Combo_ShouldRecognizeMilestones()
    {
        var expected = new[] { 50, 100, 150, 200, 250, 300, 350, 400, 500, 600, 700, 1000 };
        bool allHit = expected.All(ComboMilestones.IsMilestone);

        Check("toast: reconoce la escalera 50..350 y de 100 en 100 desde 400", allHit,
            string.Join(",", expected.Where(m => !ComboMilestones.IsMilestone(m))));

        var notMilestones = new[] { 0, 49, 51, 99, 251, 349, 351, 399, 401, 450, 550 };
        bool noneHit = notMilestones.All(m => !ComboMilestones.IsMilestone(m));

        Check("toast: no considera hito lo que no lo es", noneHit,
            string.Join(",", notMilestones.Where(ComboMilestones.IsMilestone)));
    }

    private static void Combo_ShouldDetectCrossedMilestone()
    {
        Check("toast: de 0 a 60 avisa del 50", ComboMilestones.HighestCrossed(0, 60) == 50,
            ComboMilestones.HighestCrossed(0, 60)?.ToString());

        Check("toast: de 40 a 260 avisa solo del más alto (250)",
            ComboMilestones.HighestCrossed(40, 260) == 250,
            ComboMilestones.HighestCrossed(40, 260)?.ToString());

        Check("toast: quedarse en el mismo combo no avisa",
            ComboMilestones.HighestCrossed(50, 50) is null,
            ComboMilestones.HighestCrossed(50, 50)?.ToString());

        Check("toast: bajar de combo no avisa",
            ComboMilestones.HighestCrossed(80, 20) is null,
            ComboMilestones.HighestCrossed(80, 20)?.ToString());

        Check("toast: por debajo del primer hito no avisa",
            ComboMilestones.HighestCrossed(0, 49) is null,
            ComboMilestones.HighestCrossed(0, 49)?.ToString());

        Check("toast: la escalera cruzada llega ordenada y completa",
            string.Join(",", ComboMilestones.Crossed(0, 210)) == "50,100,150,200",
            string.Join(",", ComboMilestones.Crossed(0, 210)));
    }

    private static void Combo_ShouldTrackToastRepeatModes()
    {
        var perSong = new ComboToastTracker();
        perSong.Apply(10, "s1", ComboToastRepeat.PerSong);            // línea base
        int? first = perSong.Apply(55, "s1", ComboToastRepeat.PerSong);
        perSong.Apply(10, "s1", ComboToastRepeat.PerSong);            // caída
        int? again = perSong.Apply(55, "s1", ComboToastRepeat.PerSong);

        Check("toast: una vez por canción avisa en el primer 50", first == 50, first?.ToString());
        Check("toast: una vez por canción no repite tras una caída", again is null, again?.ToString());

        var always = new ComboToastTracker();
        always.Apply(10, "s1", ComboToastRepeat.Always);
        always.Apply(55, "s1", ComboToastRepeat.Always);
        always.Apply(10, "s1", ComboToastRepeat.Always);
        int? alwaysAgain = always.Apply(55, "s1", ComboToastRepeat.Always);

        Check("toast: modo siempre repite el hito", alwaysAgain == 50, alwaysAgain?.ToString());

        var afterDrop = new ComboToastTracker();
        afterDrop.Apply(10, "s1", ComboToastRepeat.AfterDrop);
        afterDrop.Apply(55, "s1", ComboToastRepeat.AfterDrop);
        afterDrop.Apply(10, "s1", ComboToastRepeat.AfterDrop);
        int? recovered = afterDrop.Apply(55, "s1", ComboToastRepeat.AfterDrop);

        Check("toast: al recuperarlo tras una caída vuelve a avisar", recovered == 50, recovered?.ToString());

        var otherSession = new ComboToastTracker();
        otherSession.Apply(10, "s1", ComboToastRepeat.PerSong);
        otherSession.Apply(55, "s1", ComboToastRepeat.PerSong);
        int? onNewSong = otherSession.Apply(55, "s2", ComboToastRepeat.PerSong);

        Check("toast: la primera lectura de una canción nueva no avisa", onNewSong is null, onNewSong?.ToString());
    }

    private static void Combo_ShouldPickToastImages()
    {
        var random = new Random(1234);

        Check("toast: sin imágenes no hay índice", ComboToastPicker.Pick(0, true, random, -1) == -1, "count=0");

        Check("toast: con una sola imagen siempre es la misma",
            ComboToastPicker.Pick(1, true, random, 0) == 0, "count=1");

        bool neverRepeats = true;
        int previous = -1;
        for (int i = 0; i < 40; i++)
        {
            int next = ComboToastPicker.Pick(3, true, random, previous);
            if (previous >= 0 && next == previous && i > 0) neverRepeats = false;
            if (next < 0 || next > 2) neverRepeats = false;
            previous = next;
        }

        Check("toast: la imagen aleatoria nunca repite la anterior", neverRepeats, "40 tiradas");

        Check("toast: sin aleatorio usa la última imagen",
            ComboToastPicker.Pick(3, false, random, -1) == 2, "previous=-1");

        Check("toast: sin aleatorio mantiene la elegida",
            ComboToastPicker.Pick(3, false, random, 1) == 1, "previous=1");
    }

    // ---------------------------------------------------------------- helpers

    private static InputEvent Ev(int vk, InputEventKind kind) => new(vk, kind, 0);

    private static void Check(string name, bool condition, string? detail)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine($"  [ok]   {name}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  [FALLO] {name} — {detail ?? "null"}");
        }
    }
}
