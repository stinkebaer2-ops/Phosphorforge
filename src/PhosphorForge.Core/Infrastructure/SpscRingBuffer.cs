using System.Runtime.CompilerServices;

namespace PhosphorForge.Core.Infrastructure;

/// <summary>
/// Lock-freier Ringpuffer für genau einen Schreiber und genau einen Leser (SPSC).
/// Schreiben und Lesen allokieren nicht und werfen im Normalbetrieb keine Exceptions,
/// daher geeignet für den Audio-Callback.
/// </summary>
/// <typeparam name="T">Unmanaged Elementtyp (z. B. float oder ein Command-Struct).</typeparam>
public sealed class SpscRingBuffer<T> where T : unmanaged
{
    private readonly T[] _buffer;
    private readonly int _mask;

    // Getrennte Cache-Lines für Lese- und Schreibindex vermeiden False Sharing.
    private PaddedLong _writeIndex;
    private PaddedLong _readIndex;

    /// <param name="minimumCapacity">Mindestkapazität; wird auf die nächste Zweierpotenz aufgerundet.</param>
    public SpscRingBuffer(int minimumCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumCapacity, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minimumCapacity, 1 << 30);
        var capacity = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)minimumCapacity);
        _buffer = new T[capacity];
        _mask = capacity - 1;
    }

    public int Capacity => _buffer.Length;

    /// <summary>Anzahl lesbarer Elemente (Momentaufnahme).</summary>
    public int Count
    {
        get
        {
            var w = Volatile.Read(ref _writeIndex.Value);
            var r = Volatile.Read(ref _readIndex.Value);
            return (int)(w - r);
        }
    }

    /// <summary>Freier Platz für den Schreiber (Momentaufnahme).</summary>
    public int FreeSpace => Capacity - Count;

    /// <summary>Schreibt ein Element. Gibt false zurück, wenn der Puffer voll ist.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryWrite(in T item)
    {
        var w = _writeIndex.Value; // nur der Schreiber ändert diesen Wert
        var r = Volatile.Read(ref _readIndex.Value);
        if (w - r >= _buffer.Length)
        {
            return false;
        }

        _buffer[(int)(w & _mask)] = item;
        Volatile.Write(ref _writeIndex.Value, w + 1);
        return true;
    }

    /// <summary>Schreibt so viele Elemente wie Platz ist und gibt deren Anzahl zurück.</summary>
    public int Write(ReadOnlySpan<T> items)
    {
        var w = _writeIndex.Value;
        var r = Volatile.Read(ref _readIndex.Value);
        var free = _buffer.Length - (int)(w - r);
        var n = Math.Min(free, items.Length);
        if (n <= 0)
        {
            return 0;
        }

        var start = (int)(w & _mask);
        var first = Math.Min(n, _buffer.Length - start);
        items[..first].CopyTo(_buffer.AsSpan(start, first));
        if (n > first)
        {
            items.Slice(first, n - first).CopyTo(_buffer.AsSpan(0, n - first));
        }

        Volatile.Write(ref _writeIndex.Value, w + n);
        return n;
    }

    /// <summary>Liest ein Element. Gibt false zurück, wenn der Puffer leer ist.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryRead(out T item)
    {
        var r = _readIndex.Value; // nur der Leser ändert diesen Wert
        var w = Volatile.Read(ref _writeIndex.Value);
        if (r == w)
        {
            item = default;
            return false;
        }

        item = _buffer[(int)(r & _mask)];
        Volatile.Write(ref _readIndex.Value, r + 1);
        return true;
    }

    /// <summary>Liest bis zu <paramref name="destination"/>.Length Elemente und gibt deren Anzahl zurück.</summary>
    public int Read(Span<T> destination)
    {
        var r = _readIndex.Value;
        var w = Volatile.Read(ref _writeIndex.Value);
        var n = Math.Min((int)(w - r), destination.Length);
        if (n <= 0)
        {
            return 0;
        }

        var start = (int)(r & _mask);
        var first = Math.Min(n, _buffer.Length - start);
        _buffer.AsSpan(start, first).CopyTo(destination);
        if (n > first)
        {
            _buffer.AsSpan(0, n - first).CopyTo(destination[first..]);
        }

        Volatile.Write(ref _readIndex.Value, r + n);
        return n;
    }

    /// <summary>Verwirft alle lesbaren Elemente. Nur vom Leser aufrufen.</summary>
    public void Clear()
    {
        Volatile.Write(ref _readIndex.Value, Volatile.Read(ref _writeIndex.Value));
    }
}
