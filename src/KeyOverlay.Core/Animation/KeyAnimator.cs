using KeyOverlay.Core.Models;

namespace KeyOverlay.Core.Animation;

/// <summary>
/// Estado visual de una tecla en un instante dado. Es un struct para que el
/// render lo lea sin allocations: cada frame se calcula y se descarta.
/// </summary>
public struct KeyVisualState
{
    public Rgba FillColor;
    public Rgba BorderColor;
    public float BorderThickness;
    public float Scale;
    public float GlowIntensity;

    // Lane: barra que crece desde el borde inferior de la tecla.
    public float LaneHeight;
    public float LaneOffsetY;     // desplazamiento hacia arriba al soltar
    public float LaneOpacity;

    // Ripple: onda expansiva desde el centro.
    public float RippleProgress;  // 0..1, -1 = inactiva
    public float RippleScale;
    public float RippleOpacity;

    // NeonEdge: anillo que sale del borde y se apaga.
    public float RingProgress;    // 0..1, -1 = inactivo
    public float RingScale;
    public float RingOpacity;
    public float RingThickness;

    // ImpactShake: sacudida en píxeles (se aplica como translate).
    public float ShakeX;
    public float ShakeY;

    // RippleFill: relleno que sube desde la base (0..1).
    public float FillLevel;

    // LightSweep: banda de luz que cruza la tecla.
    public float SweepProgress;   // 0..1, -1 = inactiva
    public float SweepOpacity;
}

/// <summary>
/// Motor de animación sin dependencias de UI. Se alimenta con deltas de tiempo
/// (segundos) reales medidos por el Stopwatch, de modo que la animación avanza
/// igual a 60 que a 240 FPS y no depende del framerate del juego.
/// </summary>
public sealed class KeyAnimator
{
    private KeyBinding _binding;
    private Rgba _baseColor;

    // Marco configurado por el usuario: color fijo opcional y cuánto se separa su
    // grosor base de los 1.5 px originales (las animaciones mantienen su variación).
    private Rgba _borderColor;
    private bool _hasBorderColor;
    private float _borderThicknessDelta;
    private BorderAnimationMode _borderAnimation;
    private float _borderTime;         // reloj propio de las animaciones del marco

    private float _pressGlow;          // 0..1 decae
    private float _holdSeconds;        // tiempo mantenido (para el lane)
    private float _releaseSeconds;     // tiempo desde el último release
    private float _laneHeight;         // altura actual de la barra
    private float _laneOffsetY;
    private float _laneOpacity = 1f;
    private float _rippleSeconds = -1f;
    private float _popSeconds = -1f;

    private float _ringSeconds = -1f;  // NeonEdge
    private float _shakeSeconds = -1f; // ImpactShake
    private float _sweepSeconds = -1f; // LightSweep
    private float _fillLevel;          // RippleFill: 0..1

    public KeyAnimator(KeyBinding binding)
    {
        _binding = binding;
        _baseColor = Rgba.Parse(binding.Color, new Rgba(0.33f, 0.85f, 1f, 1f));
        ReadBorderConfig();
    }

    public KeyBinding Binding => _binding;

    public bool IsDown { get; private set; }

    /// <summary>Recalcula el color base y el marco (al editar el perfil en caliente).</summary>
    public void ApplyBinding(KeyBinding binding)
    {
        _binding = binding;
        _baseColor = Rgba.Parse(binding.Color, _baseColor);
        ReadBorderConfig();
    }

    private void ReadBorderConfig()
    {
        _hasBorderColor = Rgba.TryParse(_binding.BorderColor, out _borderColor);

        double thickness = double.IsFinite(_binding.BorderThickness) ? _binding.BorderThickness : 1.5;
        _borderThicknessDelta = (float)Math.Clamp(thickness, 0, 12) - 1.5f;

        _borderAnimation = Enum.IsDefined(_binding.BorderAnimation)
            ? _binding.BorderAnimation
            : BorderAnimationMode.Auto;
    }

    public void OnPress()
    {
        _pressGlow = 1f;
        _holdSeconds = 0f;
        _releaseSeconds = 0f;
        _laneHeight = 0f;
        _laneOffsetY = 0f;
        _laneOpacity = 1f;
        _rippleSeconds = 0f;
        _popSeconds = 0f;

        _ringSeconds = 0f;
        _shakeSeconds = 0f;
        _sweepSeconds = 0f;

        // El relleno arranca con una fracción visible: si empezara en 0, el primer
        // frame tras la pulsación se vería idéntico al estado de reposo.
        _fillLevel = 0.15f;

        IsDown = true;
    }

    public void OnRelease()
    {
        if (!IsDown) return;
        IsDown = false;
        _releaseSeconds = 0f;
    }

    /// <summary>
    /// Avanza la simulación. <paramref name="dt"/> en segundos, clampeado por el
    /// llamador a ~0.1s para evitar saltos tras un stall.
    /// </summary>
    public void Advance(float dt, AnimationSettings settings)
    {
        if (dt <= 0f) return;

        _borderTime += dt;
        _pressGlow = MathF.Max(0f, _pressGlow - dt / (float)Math.Max(0.016, settings.PulseDecaySeconds));

        if (IsDown)
        {
            _holdSeconds += dt;
            _laneHeight = MathF.Min(
                (float)settings.LaneMaxHeight,
                _laneHeight + (float)settings.LaneGrowthSpeed * dt);

            // El relleno sube hasta llenar la tecla; al soltar cae.
            _fillLevel = MathF.Min(1f, _fillLevel + dt / (float)Math.Max(0.02, settings.FillRiseSeconds));
        }
        else
        {
            _releaseSeconds += dt;

            _fillLevel = MathF.Max(0f, _fillLevel - dt / (float)Math.Max(0.02, settings.FillFadeSeconds));

            if (_laneHeight > 0f)
            {
                _laneOffsetY += (float)settings.LaneScrollSpeed * dt;
                _laneOpacity = MathF.Max(0f, 1f - _releaseSeconds / (float)Math.Max(0.01, settings.LaneFadeSeconds));

                // La barra "sale" de la tecla y muere al agotar el shaft.
                if (_laneOffsetY >= (float)settings.LaneShaftHeight || _laneOpacity <= 0f)
                {
                    _laneHeight = 0f;
                    _laneOffsetY = 0f;
                    _laneOpacity = 1f;
                }
            }
        }

        if (_rippleSeconds >= 0f)
        {
            _rippleSeconds += dt;
            if (_rippleSeconds > (float)settings.RippleDuration) _rippleSeconds = -1f;
        }

        if (_popSeconds >= 0f)
        {
            _popSeconds += dt;
            if (_popSeconds > 0.6f) _popSeconds = -1f;
        }

        if (_ringSeconds >= 0f)
        {
            _ringSeconds += dt;
            if (_ringSeconds > (float)settings.NeonRingDuration) _ringSeconds = -1f;
        }

        if (_shakeSeconds >= 0f)
        {
            _shakeSeconds += dt;
            if (_shakeSeconds > (float)settings.ShakeDuration) _shakeSeconds = -1f;
        }

        if (_sweepSeconds >= 0f)
        {
            _sweepSeconds += dt;
            if (_sweepSeconds > (float)settings.SweepDuration) _sweepSeconds = -1f;
        }
    }

    public KeyVisualState Compute(AnimationSettings settings)
    {
        var state = new KeyVisualState
        {
            Scale = 1f,
            LaneOpacity = _laneOpacity,
            RippleProgress = -1f,
            RingProgress = -1f,
            SweepProgress = -1f,
            BorderThickness = 0f
        };

        state.FillColor = _baseColor;
        state.BorderColor = _baseColor.Scale(0.55f);
        state.BorderThickness = 1.5f;

        switch (settings.Mode)
        {
            case AnimationMode.ScrollingLane:
                ApplyLane(ref state, settings);
                break;
            case AnimationMode.PulseGlow:
                ApplyPulse(ref state, settings);
                break;
            case AnimationMode.ScalePopRipple:
                ApplyPopRipple(ref state, settings);
                break;
            case AnimationMode.NeonEdge:
                ApplyNeonEdge(ref state, settings);
                break;
            case AnimationMode.ImpactShake:
                ApplyImpactShake(ref state, settings);
                break;
            case AnimationMode.RippleFill:
                ApplyRippleFill(ref state, settings);
                break;
            case AnimationMode.BeatFlash:
                ApplyBeatFlash(ref state, settings);
                break;
            case AnimationMode.LightSweep:
                ApplyLightSweep(ref state, settings);
                break;
            case AnimationMode.HeartbeatPulse:
                ApplyHeartbeat(ref state, settings);
                break;
        }

        ApplyBorder(ref state);

        return state;
    }

    /// <summary>
    /// Aplica el marco configurado sobre el estado que dejó la animación de la tecla.
    /// En <see cref="BorderAnimationMode.Auto"/> conserva el grosor animado y hace
    /// reaccionar al color propio; con animación de marco propia, esta marca el
    /// color y el grosor del borde y la animación de la tecla sigue con el resto.
    /// </summary>
    private void ApplyBorder(ref KeyVisualState state)
    {
        if (_borderAnimation == BorderAnimationMode.Auto)
        {
            state.BorderThickness = MathF.Max(0f, state.BorderThickness + _borderThicknessDelta);

            if (_hasBorderColor)
            {
                // En reposo se ve el color elegido; al pulsar o mantener se ilumina
                // hacia blanco igual que lo haría el color derivado de la tecla.
                state.BorderColor = Lighten(_borderColor, ComputeLit(state.BorderColor));
            }

            return;
        }

        Rgba rest = _hasBorderColor ? _borderColor : _baseColor.Scale(0.55f);
        float baseThickness = MathF.Max(0f, 1.5f + _borderThicknessDelta);

        switch (_borderAnimation)
        {
            case BorderAnimationMode.Pulse:
            {
                float pulse = _pressGlow;
                if (IsDown)
                {
                    // Mantenida: sigue latiendo a ~2.2 Hz mientras el pressGlow se apaga.
                    pulse = MathF.Max(pulse, 0.55f + 0.45f * MathF.Sin(_holdSeconds * MathF.Tau * 2.2f));
                }

                pulse = Math.Clamp(pulse, 0f, 1f);
                state.BorderColor = Lighten(rest, pulse);
                state.BorderThickness = baseThickness + 2.5f * pulse;
                break;
            }

            case BorderAnimationMode.Breathing:
            {
                // Ciclo suave de 2.4 s: se apaga (oscurece) y vuelve a brillar.
                float breath = 0.5f + 0.5f * MathF.Sin(_borderTime * MathF.Tau / 2.4f);
                state.BorderColor = Rgba.Lerp(rest.Scale(0.6f), Lighten(rest, 0.6f), breath);
                state.BorderThickness = baseThickness + 1.5f * breath;
                break;
            }

            case BorderAnimationMode.Rainbow:
                state.BorderColor = Rainbow(rest, _borderTime);
                state.BorderThickness = baseThickness;
                break;

            case BorderAnimationMode.Flash:
            {
                float flash = Math.Clamp(_pressGlow, 0f, 1f);
                state.BorderColor = Rgba.Lerp(rest, new Rgba(1f, 1f, 1f, rest.A), flash);
                state.BorderThickness = baseThickness + 3.5f * flash;
                break;
            }
        }
    }

    /// <summary>Cuánto se ha iluminado el borde de la animación respecto al reposo (0..1.4).</summary>
    private float ComputeLit(Rgba animated)
    {
        float baseLum = Luminance(_baseColor);
        float restLum = baseLum * 0.55f;
        float range = MathF.Max(0.06f, baseLum - restLum);
        return Math.Clamp((Luminance(animated) - restLum) / range, 0f, 1.4f);
    }

    /// <summary>Aclara un color hacia blanco conservando su alfa (0 = igual, 1 = 60 % blanco).</summary>
    private static Rgba Lighten(Rgba color, float amount) =>
        Rgba.Lerp(color, new Rgba(1f, 1f, 1f, color.A), Math.Clamp(amount, 0f, 1f) * 0.6f);

    private static float Luminance(in Rgba c) => 0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B;

    /// <summary>Arcoíris: una vuelta completa cada 4 s, conservando el alfa del color base.</summary>
    private static Rgba Rainbow(Rgba rest, float time)
    {
        var hsv = HsvColor.FromRgba(rest);
        double hue = (time * 90.0) % 360.0;
        return new HsvColor(hue, Math.Max(hsv.S, 0.85), Math.Max(hsv.V, 0.9)).ToRgba(rest.A);
    }

    private void ApplyLane(ref KeyVisualState state, AnimationSettings settings)
    {
        state.LaneHeight = _laneHeight;
        state.LaneOffsetY = _laneOffsetY;

        if (IsDown)
        {
            // La tecla base se ilumina suavemente al mantener.
            float holdTint = MathF.Min(1f, _holdSeconds / 0.12f);
            state.FillColor = Rgba.Lerp(_baseColor, _baseColor.Scale(1.35f), holdTint * 0.6f);
            state.BorderColor = _baseColor;
            state.BorderThickness = 2.5f;
            state.GlowIntensity = 0.55f * (float)settings.GlowStrength;
        }
        else
        {
            state.GlowIntensity = _pressGlow * 0.35f * (float)settings.GlowStrength;
        }
    }

    private void ApplyPulse(ref KeyVisualState state, AnimationSettings settings)
    {
        float glow = _pressGlow;
        state.FillColor = Rgba.Lerp(_baseColor, Rgba.White, glow * 0.55f);
        state.BorderColor = Rgba.Lerp(_baseColor.Scale(0.5f), _baseColor, glow);
        state.BorderThickness = 1.5f + 6f * glow;
        state.GlowIntensity = glow * 2.4f * (float)settings.GlowStrength;

        if (IsDown)
            state.GlowIntensity = MathF.Max(state.GlowIntensity, 1.4f * (float)settings.GlowStrength);
    }

    private void ApplyPopRipple(ref KeyVisualState state, AnimationSettings settings)
    {
        float pop = 0f;
        if (_popSeconds >= 0f)
        {
            // Oscilación senoidal amortiguada: rebote elástico con overshoot.
            float t = _popSeconds;
            float env = MathF.Exp(-t * (float)settings.ScalePopDecay);
            pop = MatrixSin(t * (float)settings.ScalePopFrequency) * env;
        }

        state.Scale = 1f + pop * (float)settings.ScalePopAmount;
        state.FillColor = Rgba.Lerp(_baseColor, _baseColor.Scale(1.6f), MathF.Max(0f, pop));
        state.BorderColor = Rgba.Lerp(_baseColor.Scale(0.5f), _baseColor, MathF.Max(0f, pop));
        state.BorderThickness = IsDown ? 3f : 1.5f;
        state.GlowIntensity = IsDown ? 1.1f * (float)settings.GlowStrength : 0f;

        if (_rippleSeconds >= 0f)
        {
            float rp = _rippleSeconds / MathF.Max(0.01f, (float)settings.RippleDuration);
            state.RippleProgress = Math.Clamp(rp, 0f, 1f);
            state.RippleScale = 1f + (float)settings.RippleMaxScale * EaseOutCubic(state.RippleProgress);
            state.RippleOpacity = (1f - state.RippleProgress) * 0.55f;
        }
    }

    /// <summary>Borde neón: el cuerpo se enciende y un anillo sale del contorno.</summary>
    private void ApplyNeonEdge(ref KeyVisualState state, AnimationSettings settings)
    {
        float lit = IsDown ? 1f : _pressGlow * 0.9f;

        state.FillColor = Rgba.Lerp(_baseColor.Scale(0.85f), _baseColor.Scale(1.45f), lit);
        state.BorderColor = Rgba.Lerp(_baseColor, Rgba.White, lit * 0.45f);
        state.BorderThickness = 2f + 3f * lit;
        state.GlowIntensity = lit * 1.9f * (float)settings.GlowStrength;

        if (_ringSeconds < 0f) return;

        float rp = Math.Clamp(
            _ringSeconds / MathF.Max(0.01f, (float)settings.NeonRingDuration), 0f, 1f);

        state.RingProgress = rp;
        state.RingScale = 1f + (float)settings.NeonRingMaxScale * EaseOutCubic(rp);
        state.RingOpacity = (1f - rp) * 0.85f;
        state.RingThickness = (float)settings.NeonRingThickness * (1f - rp * 0.55f);
    }

    /// <summary>Impacto: la tecla se hunde y vibra con amplitud decreciente.</summary>
    private void ApplyImpactShake(ref KeyVisualState state, AnimationSettings settings)
    {
        state.FillColor = Rgba.Lerp(_baseColor, _baseColor.Scale(1.5f), _pressGlow);
        state.BorderColor = Rgba.Lerp(_baseColor, Rgba.White, _pressGlow * 0.4f);
        state.BorderThickness = 1.5f + 3f * _pressGlow;
        state.GlowIntensity = _pressGlow * 1.5f * (float)settings.GlowStrength;

        if (_shakeSeconds < 0f) return;

        float t = _shakeSeconds;
        float env = MathF.Exp(-t * (float)settings.ShakeDecay);
        float freq = (float)settings.ShakeFrequency;

        state.ShakeX = MathF.Sin(t * freq) * env * (float)settings.ShakeAmount;
        state.ShakeY = MathF.Cos(t * freq * 1.37f) * env * (float)settings.ShakeAmount * 0.45f;

        // Compresión breve al impactar, recuperada por el mismo sobreimpulso.
        state.Scale = 1f - 0.06f * env;
    }

    /// <summary>Relleno ascendente: el color sube desde la base mientras se mantiene.</summary>
    private void ApplyRippleFill(ref KeyVisualState state, AnimationSettings settings)
    {
        float level = _fillLevel;

        state.FillLevel = level;
        state.FillColor = Rgba.Lerp(_baseColor.Scale(0.5f), _baseColor.Scale(1.15f), level);
        state.BorderColor = Rgba.Lerp(_baseColor.Scale(0.45f), _baseColor, level);
        state.BorderThickness = 1.5f + 2.5f * level;
        state.GlowIntensity = level * 1.3f * (float)settings.GlowStrength;
    }

    /// <summary>Destello blanco seco, corto y brillante.</summary>
    private void ApplyBeatFlash(ref KeyVisualState state, AnimationSettings settings)
    {
        // Envolvente asimétrica: subida inmediata y caída exponencial corta.
        float t = IsDown ? _holdSeconds : _releaseSeconds;
        float env = MathF.Exp(-t / MathF.Max(0.01f, (float)settings.FlashDuration));
        float flash = MathF.Max(env, _pressGlow * 0.35f);

        state.FillColor = Rgba.Lerp(_baseColor, Rgba.White, flash * (float)settings.FlashStrength);
        state.BorderColor = Rgba.Lerp(_baseColor, Rgba.White, flash);
        state.BorderThickness = 1.5f + 4.5f * flash;
        state.GlowIntensity = flash * 2.2f * (float)settings.GlowStrength;
        state.Scale = 1f + 0.035f * flash;
    }

    /// <summary>Barrido de luz que cruza la tecla de lado a lado.</summary>
    private void ApplyLightSweep(ref KeyVisualState state, AnimationSettings settings)
    {
        float lit = IsDown ? 1f : _pressGlow * 0.7f;

        state.FillColor = Rgba.Lerp(_baseColor.Scale(0.9f), _baseColor.Scale(1.3f), lit);
        state.BorderColor = Rgba.Lerp(_baseColor.Scale(0.55f), _baseColor, lit);
        state.BorderThickness = 1.5f + 2f * lit;
        state.GlowIntensity = lit * 1.2f * (float)settings.GlowStrength;

        if (_sweepSeconds < 0f) return;

        float sp = Math.Clamp(
            _sweepSeconds / MathF.Max(0.01f, (float)settings.SweepDuration), 0f, 1f);

        state.SweepProgress = sp;
        // Aparece y desaparece en los extremos para no cortar de golpe.
        state.SweepOpacity = MathF.Sin(sp * MathF.PI) * 0.75f;
    }

    /// <summary>Latido doble continuo mientras la tecla está mantenida.</summary>
    private void ApplyHeartbeat(ref KeyVisualState state, AnimationSettings settings)
    {
        float period = MathF.Max(0.15f, (float)settings.HeartbeatPeriod);
        float pulse = 0f;

        if (IsDown)
        {
            float phase = _holdSeconds / period;
            phase -= MathF.Floor(phase);   // 0..1 dentro del ciclo

            // Dos golpes por ciclo: el segundo más suave.
            pulse = MathF.Max(
                Beat(phase, 0.06f, 0.10f),
                0.55f * Beat(phase, 0.30f, 0.10f));
        }

        // Latido suelto al pulsar y soltar rápido (tecla no mantenida).
        pulse = MathF.Max(pulse, _pressGlow * 0.8f);

        float strength = (float)settings.HeartbeatStrength;

        state.Scale = 1f + 0.055f * strength * pulse;
        state.FillColor = Rgba.Lerp(_baseColor, _baseColor.Scale(1.55f), pulse);
        state.BorderColor = Rgba.Lerp(_baseColor.Scale(0.5f), Rgba.White, pulse * 0.6f);
        state.BorderThickness = 1.5f + 2.5f * pulse;
        state.GlowIntensity = pulse * 1.7f * (float)settings.GlowStrength;
    }

    /// <summary>Golpe gaussiano centrado en <paramref name="center"/> (fase 0..1).</summary>
    private static float Beat(float phase, float center, float width)
    {
        float d = (phase - center) / width;
        return MathF.Exp(-d * d);
    }

    // sin(t) con amortiguación ya aplicada por separado; nombre explícito para evitar confusión con matrices.
    private static float MatrixSin(float x) => MathF.Sin(x);

    private static float EaseOutCubic(float t)
    {
        float inv = 1f - t;
        return 1f - inv * inv * inv;
    }
}
