namespace KeyOverlay.Core.Stats;

/// <summary>
/// Contadores por tecla. Vive únicamente en el hilo de UI/render; el hilo del
/// hook solo empuja eventos a la cola. Sin locks, sin volatilidad.
/// </summary>
public sealed class KeyStats
{
    public int VirtualKey { get; }

    /// <summary>Pulsaciones totales de la sesión (sin contar autorepeat).</summary>
    public long TotalPresses { get; private set; }

    /// <summary>Instantes (ticks del Stopwatch) de las pulsaciones dentro de la ventana KPS.</summary>
    private readonly long[] _window;
    private int _windowCount;
    private int _windowStart;

    public bool IsDown { get; private set; }

    /// <summary>Última pulsación registrada, para animar el flash/ripple.</summary>
    public long LastPressTimestamp { get; private set; }

    /// <summary>Ticks de duración de la pulsación anterior, informativo.</summary>
    public long LastHoldTicks { get; private set; }

    private long _pressedAt;

    public KeyStats(int virtualKey, int kpsWindowCapacity = 128)
    {
        VirtualKey = virtualKey;
        _window = new long[kpsWindowCapacity];
    }

    /// <summary>
    /// Registra una pulsación. El primer Down cuenta; los siguientes Down
    /// (autorepeat) se ignoran mientras <see cref="IsDown"/> sea true.
    /// Devuelve true si la pulsación fue contabilizada.
    /// </summary>
    public bool OnDown(long timestamp)
    {
        if (IsDown) return false;

        IsDown = true;
        _pressedAt = timestamp;
        LastPressTimestamp = timestamp;
        TotalPresses++;
        PushWindow(timestamp);
        return true;
    }

    public bool OnUp(long timestamp)
    {
        if (!IsDown) return false;

        IsDown = false;
        LastHoldTicks = Math.Max(0, timestamp - _pressedAt);
        return true;
    }

    /// <summary>Fuerza el estado a "suelto" (al cambiar de perfil o perder el foco).</summary>
    public void Release(long timestamp)
    {
        if (IsDown) OnUp(timestamp);
    }

    public void ResetCounters()
    {
        TotalPresses = 0;
        _windowCount = 0;
        _windowStart = 0;
    }

    private void PushWindow(long timestamp)
    {
        int idx = (_windowStart + _windowCount) % _window.Length;
        _window[idx] = timestamp;
        if (_windowCount < _window.Length) _windowCount++;
        else _windowStart = (_windowStart + 1) % _window.Length;
    }

    /// <summary>
    /// KPS en ventana móvil de <paramref name="windowTicks"/>.
    /// Se usa Rate = count / windowSeconds, así refleja "pulsaciones en el último segundo".
    /// </summary>
    public double GetKps(long nowTicks, long windowTicks)
    {
        if (windowTicks <= 0) return 0;

        int kept = 0;
        for (int i = 0; i < _windowCount; i++)
        {
            long ts = _window[(_windowStart + i) % _window.Length];
            if (nowTicks - ts <= windowTicks) kept++;
        }

        return kept * (double)System.Diagnostics.Stopwatch.Frequency / windowTicks;
    }

    /// <summary>
    /// Cantidad de pulsaciones dentro de la ventana (útil para mostrar "12/1s").
    /// </summary>
    public int CountInWindow(long nowTicks, long windowTicks)
    {
        int kept = 0;
        for (int i = 0; i < _windowCount; i++)
        {
            long ts = _window[(_windowStart + i) % _window.Length];
            if (nowTicks - ts <= windowTicks) kept++;
        }
        return kept;
    }
}

/// <summary>Agregados de la sesión para el panel de métricas.</summary>
public sealed class SessionMetrics
{
    private readonly Dictionary<int, KeyStats> _perKey = new();
    public long KpsWindowTicks { get; set; }
    public double PeakKps { get; private set; }
    public long PeakKpsTimestamp { get; private set; }

    public KeyStats Get(int virtualKey)
    {
        if (!_perKey.TryGetValue(virtualKey, out var stats))
        {
            stats = new KeyStats(virtualKey);
            _perKey[virtualKey] = stats;
        }
        return stats;
    }

    public bool TryGet(int virtualKey, out KeyStats stats) => _perKey.TryGetValue(virtualKey, out stats!);

    public IEnumerable<KeyStats> All => _perKey.Values;

    public long GrandTotal => _perKey.Values.Sum(k => k.TotalPresses);

    /// <summary>KPS global = suma de KPS de todas las teclas.</summary>
    public double TotalKps(long nowTicks)
    {
        double sum = 0;
        foreach (var k in _perKey.Values) sum += k.GetKps(nowTicks, KpsWindowTicks);
        return sum;
    }

    /// <summary>Debe llamarse una vez por frame para actualizar el pico.</summary>
    public void UpdatePeak(long nowTicks)
    {
        double kps = TotalKps(nowTicks);
        if (kps > PeakKps)
        {
            PeakKps = kps;
            PeakKpsTimestamp = nowTicks;
        }
    }

    public void ResetAll()
    {
        foreach (var k in _perKey.Values) k.ResetCounters();
        PeakKps = 0;
        PeakKpsTimestamp = 0;
    }

    public void Clear()
    {
        _perKey.Clear();
        PeakKps = 0;
        PeakKpsTimestamp = 0;
    }
}
