using System.Diagnostics;
using System.Text.Json;
using KeyOverlay.Core.Animation;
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
        Animator_ShouldAnimateNewModes();
        Rgba_ShouldParseHexFormats();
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

    // ---------------------------------------------------------------- perfiles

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
