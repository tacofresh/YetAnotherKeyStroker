namespace KeyOverlay.Core.Input;

public enum InputEventKind : byte
{
    Down,
    Up
}

/// <summary>
/// Evento inmutable producido por el hilo del hook. <see cref="Timestamp"/> son
/// ticks de <see cref="System.Diagnostics.Stopwatch"/> (alta resolución y
/// monotónicos), no DateTime.
/// </summary>
/// <remarks>
/// El hilo del hook ya elimina los autorepeat del SO y filtra la entrada
/// inyectada, así que la cola solo transporta flancos reales Down/Up.
/// </remarks>
public readonly record struct InputEvent(int VirtualKey, InputEventKind Kind, long Timestamp);

/// <summary>
/// Cola SPSC (un productor = hilo del hook, un consumidor = UI/render).
/// Escrita a mano en lugar de <c>ConcurrentQueue</c> para no asignar memoria por
/// evento y no bloquear nunca: en un spam de 20+ pulsaciones/s, un GC a mitad de
/// frame es justo lo que queremos evitar.
/// </summary>
public sealed class InputEventQueue
{
    private readonly InputEvent[] _buffer;
    private readonly int _mask;
    private long _head;   // solo lo escribe el productor
    private long _tail;   // solo lo escribe el consumidor
    private long _dropped;

    public InputEventQueue(int capacity = 8192)
    {
        if (capacity < 2 || (capacity & (capacity - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), "La capacidad debe ser potencia de 2.");

        _buffer = new InputEvent[capacity];
        _mask = capacity - 1;
    }

    public long DroppedCount => Interlocked.Read(ref _dropped);

    /// <summary>Productor. Nunca bloquea: si se llena, descarta y contabiliza.</summary>
    public void Enqueue(in InputEvent evt)
    {
        long head = _head;
        long next = head + 1;

        if (next - Interlocked.Read(ref _tail) > _mask)
        {
            Interlocked.Increment(ref _dropped);
            return;
        }

        _buffer[head & _mask] = evt;
        Volatile.Write(ref _head, next);
    }

    /// <summary>Consumidor. False cuando la cola está vacía.</summary>
    public bool TryDequeue(out InputEvent evt)
    {
        long tail = _tail;
        if (tail == Volatile.Read(ref _head))
        {
            evt = default;
            return false;
        }

        evt = _buffer[tail & _mask];
        Volatile.Write(ref _tail, tail + 1);
        return true;
    }

    /// <summary>Vacía hasta un máximo, para no monopolizar el frame.</summary>
    public int Drain(Span<InputEvent> destination)
    {
        int written = 0;
        while (written < destination.Length && TryDequeue(out var evt))
            destination[written++] = evt;
        return written;
    }

    public void Clear()
    {
        while (TryDequeue(out _)) { }
    }
}
