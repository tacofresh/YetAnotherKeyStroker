namespace KeyOverlay.Core.Input;

/// <summary>
/// Detector de secuencias de teclado para atajos globales (reset, modo edición).
/// </summary>
/// <remarks>
/// No se usa <c>RegisterHotKey</c> a propósito: esa API reserva la combinación
/// a nivel de sistema y la roba del juego, lo que rompería atajos dentro de FNF
/// o Roblox. Aquí solo observamos el flujo que ya nos llega del hook.
/// El orden de las teclas da igual: vale Ctrl→Alt→R o R→Alt→Ctrl.
/// </remarks>
public sealed class HotkeyMatcher
{
    private HotkeySpec _spec;
    private readonly HashSet<int> _down = new(8);
    private bool _armed = true;

    public HotkeyMatcher(string? spec)
    {
        _spec = HotkeySpec.Parse(spec);
    }

    /// <summary>Cambia la combinación en caliente (al cargar otro perfil).</summary>
    public void Rebind(string? spec)
    {
        _spec = HotkeySpec.Parse(spec);
        Reset();
    }

    public bool IsValid => _spec.VirtualKey > 0;

    public HotkeySpec Spec => _spec;

    /// <summary>True exactamente una vez por pulsación completa de la combinación.</summary>
    public bool Feed(in InputEvent evt)
    {
        if (!IsValid) return false;

        if (evt.Kind == InputEventKind.Down)
        {
            _down.Add(evt.VirtualKey);

            if (_armed && IsComplete())
            {
                _armed = false;
                return true;
            }
        }
        else
        {
            _down.Remove(evt.VirtualKey);

            // Re-armar al soltar la tecla principal: permite disparar repetidamente.
            if (evt.VirtualKey == _spec.VirtualKey) _armed = true;
        }

        return false;
    }

    private bool IsComplete()
    {
        if (!_down.Contains(_spec.VirtualKey)) return false;

        if (_spec.Ctrl && !HasAny(VirtualKeys.Control, VirtualKeys.LControl, VirtualKeys.RControl)) return false;
        if (_spec.Alt && !HasAny(VirtualKeys.Alt, VirtualKeys.LAlt, VirtualKeys.RAlt)) return false;
        if (_spec.Shift && !HasAny(VirtualKeys.Shift, VirtualKeys.LShift, VirtualKeys.RShift)) return false;
        if (_spec.Win && !HasAny(VirtualKeys.LWin, VirtualKeys.RWin)) return false;

        return true;
    }

    private bool HasAny(params int[] keys)
    {
        foreach (int k in keys)
            if (_down.Contains(k)) return true;
        return false;
    }

    public void Reset()
    {
        _down.Clear();
        _armed = true;
    }
}

/// <summary>Atajo interpretado, serializable como "Ctrl+Alt+R".</summary>
public readonly record struct HotkeySpec(int VirtualKey, bool Ctrl, bool Alt, bool Shift, bool Win)
{
    public static HotkeySpec Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new(-1, false, false, false, false);

        bool ctrl = false, alt = false, shift = false, win = false;
        int vk = -1;

        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    ctrl = true;
                    continue;
                case "alt":
                    alt = true;
                    continue;
                case "shift":
                    shift = true;
                    continue;
                case "win":
                case "meta":
                    win = true;
                    continue;
            }

            int parsed = VirtualKeys.Parse(raw);
            if (parsed > 0) vk = parsed;
        }

        return new HotkeySpec(vk, ctrl, alt, shift, win);
    }

    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        if (Win) parts.Add("Win");
        if (VirtualKey > 0) parts.Add(VirtualKeys.GetDisplayName(VirtualKey));
        return string.Join("+", parts);
    }
}
