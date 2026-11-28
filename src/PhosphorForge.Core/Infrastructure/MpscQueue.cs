namespace PhosphorForge.Core.Infrastructure;

/// <summary>
/// Begrenzte, lock-freie Queue für mehrere Schreiber (UI, MIDI) und genau einen Leser (Audio-Callback).
/// Nach dem Verfahren von D. Vyukov: jede Zelle trägt eine Sequenznummer, Schreiber reservieren
/// Plätze per CompareExchange. Lesen allokiert nicht, sperrt nicht und wirft nicht.
/// </summary>
public sealed class MpscQueue<T> where T : unmanaged
{
    private readonly Cell[] _cells;
    private readonly long _mask;
    private PaddedLong _enqueuePos;
    private PaddedLong _dequeuePos;

    public MpscQueue(int minimumCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumCapacity, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minimumCapacity, 1 << 24);
        var capacity = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)minimumCapacity);
        _cells = new Cell[capacity];
        for (var i = 0; i < capacity; i++)
        {
            _cells[i].Sequence = i;
        }

        _mask = capacity - 1;
    }

    public int Capacity => _cells.Length;

    /// <summary>Fügt ein Element hinzu; false, wenn die Queue voll ist. Thread-sicher für mehrere Schreiber.</summary>
    public bool TryEnqueue(in T item)
    {
        var pos = Volatile.Read(ref _enqueuePos.Value);
        while (true)
        {
            ref var cell = ref _cells[pos & _mask];
            var seq = Volatile.Read(ref cell.Sequence);
            var dif = seq - pos;
            if (dif == 0)
            {
                if (Interlocked.CompareExchange(ref _enqueuePos.Value, pos + 1, pos) == pos)
                {
                    cell.Item = item;
                    Volatile.Write(ref cell.Sequence, pos + 1);
                    return true;
                }

                pos = Volatile.Read(ref _enqueuePos.Value);
            }
            else if (dif < 0)
            {
                return false; // voll
            }
            else
            {
                pos = Volatile.Read(ref _enqueuePos.Value);
            }
        }
    }

    /// <summary>Entnimmt ein Element; false, wenn leer. Nur vom einen Leser aufrufen.</summary>
    public bool TryDequeue(out T item)
    {
        var pos = _dequeuePos.Value;
        ref var cell = ref _cells[pos & _mask];
        var seq = Volatile.Read(ref cell.Sequence);
        if (seq - (pos + 1) != 0)
        {
            item = default;
            return false;
        }

        item = cell.Item;
        _dequeuePos.Value = pos + 1;
        Volatile.Write(ref cell.Sequence, pos + _mask + 1);
        return true;
    }

    private struct Cell
    {
        public long Sequence;
        public T Item;
    }
}
