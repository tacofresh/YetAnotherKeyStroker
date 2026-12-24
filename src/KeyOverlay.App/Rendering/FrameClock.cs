using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace KeyOverlay.App.Rendering;

/// <summary>
/// Reloj de frames de alta resolución.
/// </summary>
/// <remarks>
/// <para>
/// Un <see cref="DispatcherTimer"/> tiene granularidad de ~15.6 ms, lo que hace
/// imposible un cap fiable de 144 o 240 Hz. Aquí se usa <c>timeBeginPeriod(1)</c>
/// para afinar el temporizador del sistema y un hilo dedicado que duerme y hace
/// spin hasta el instante exacto del siguiente frame, publicando el tick al hilo
/// de UI con prioridad <see cref="DispatcherPriority.Render"/>.
/// </para>
/// <para>
/// El hilo de UI nunca se bloquea: si el frame anterior sigue en curso, el tick
/// se descarta (backpressure) en vez de acumularse en la cola del dispatcher.
/// </para>
/// <para>
/// Honestidad técnica: WPF compone a la frecuencia del monitor, así que con un
/// panel de 60 Hz se ven 60 fps aunque la simulación corra a 240. La simulación
/// a tasa alta sí aporta: mantiene el movimiento correcto en el tiempo y evita
/// el aliasing de las barras al soltar muy rápido. Para 240 Hz reales de salida
/// hace falta el camino Direct2D/D3D (ver README).
/// </para>
/// </remarks>
internal sealed class FrameClock : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Action<double> _onTick;

    private Thread? _thread;
    private volatile bool _running;
    private int _busy;
    private int _targetFps = 120;
    private long _lastTimestamp;
    private int _droppedTicks;

    public FrameClock(Dispatcher dispatcher, Action<double> onTick)
    {
        _dispatcher = dispatcher;
        _onTick = onTick;
    }

    public int TargetFps
    {
        get => Volatile.Read(ref _targetFps);
        set => Volatile.Write(ref _targetFps, Math.Clamp(value, 30, 500));
    }

    public int DroppedTicks => Volatile.Read(ref _droppedTicks);

    public void Start()
    {
        if (_running) return;

        _running = true;
        _lastTimestamp = Stopwatch.GetTimestamp();

        TimePeriod.Begin();

        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "KeyOverlay.FrameClock",
            Priority = ThreadPriority.AboveNormal
        };
        _thread.Start();
    }

    private void Loop()
    {
        while (_running)
        {
            int fps = TargetFps;
            double frameSeconds = 1.0 / fps;
            long periodTicks = (long)(frameSeconds * Stopwatch.Frequency);

            long target = _lastTimestamp + periodTicks;
            long now = Stopwatch.GetTimestamp();

            // Dormir la mayor parte del frame y reservar el último tramo para spin.
            while (now < target)
            {
                long remaining = target - now;
                if (remaining > Stopwatch.Frequency / 1000)
                    Thread.Sleep(1);
                else
                    Thread.SpinWait(32);

                now = Stopwatch.GetTimestamp();
            }

            long elapsed = now - _lastTimestamp;
            _lastTimestamp = now;

            // Si el render va retrasado, no acumular: reanclar el reloj al presente.
            if (elapsed > periodTicks * 4)
            {
                _lastTimestamp = now;
                elapsed = periodTicks;
            }

            double dt = Math.Clamp(elapsed / (double)Stopwatch.Frequency, 0.0005, 0.1);

            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            {
                Interlocked.Increment(ref _droppedTicks);
                continue;
            }

            _dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
            {
                try
                {
                    _onTick(dt);
                }
                finally
                {
                    Interlocked.Exchange(ref _busy, 0);
                }
            }));
        }
    }

    public void Stop()
    {
        if (!_running) return;

        _running = false;
        _thread?.Join(TimeSpan.FromSeconds(1));
        _thread = null;
        TimePeriod.End();
    }

    public void Dispose() => Stop();

    /// <summary>timeBeginPeriod(1): afina el scheduler para que Sleep(1) sea ~1 ms.</summary>
    private static class TimePeriod
    {
        [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
        private static extern uint TimeBeginPeriod(uint period);

        [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
        private static extern uint TimeEndPeriod(uint period);

        private static int _refCount;

        public static void Begin()
        {
            if (Interlocked.Increment(ref _refCount) == 1) TimeBeginPeriod(1);
        }

        public static void End()
        {
            if (Interlocked.Decrement(ref _refCount) == 0) TimeEndPeriod(1);
        }
    }
}
