using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Infrastructure;

namespace PhosphorForge.Rendering;

/// <summary>
/// Hält die zuletzt ausgegebenen Scope-Samples (UI-Seite). Pro Frame werden alle neuen Samples
/// aus dem Audio-Ring übernommen; der Renderer fragt dann die jüngsten N Samples ab.
/// </summary>
public sealed class ScopeHistory
{
    private readonly ScopeSample[] _data;
    private readonly ScopeSample[] _scratch;
    private long _written;

    public ScopeHistory(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 16);
        _data = new ScopeSample[capacity];
        _scratch = new ScopeSample[4096];
    }

    public int Capacity => _data.Length;

    /// <summary>Anzahl der seit Erzeugung insgesamt übernommenen Samples.</summary>
    public long TotalWritten => _written;

    /// <summary>Anzahl der beim letzten <see cref="Pull"/> neu hinzugekommenen Samples.</summary>
    public int LastPulled { get; private set; }

    /// <summary>Übernimmt alle verfügbaren Samples aus dem Ring.</summary>
    public int Pull(SpscRingBuffer<ScopeSample> source)
    {
        var total = 0;
        int n;
        while ((n = source.Read(_scratch)) > 0)
        {
            Append(_scratch.AsSpan(0, n));
            total += n;
        }

        LastPulled = total;
        return total;
    }

    public void Append(ReadOnlySpan<ScopeSample> samples)
    {
        if (samples.Length >= _data.Length)
        {
            samples = samples[^_data.Length..];
        }

        var start = (int)(_written % _data.Length);
        var first = Math.Min(samples.Length, _data.Length - start);
        samples[..first].CopyTo(_data.AsSpan(start));
        samples[first..].CopyTo(_data);
        _written += samples.Length;
    }

    /// <summary>Kopiert die jüngsten Samples (älteste zuerst) und gibt deren Anzahl zurück.</summary>
    public int CopyLatest(Span<ScopeSample> destination)
    {
        var count = (int)Math.Min(Math.Min(destination.Length, _data.Length), _written);
        if (count == 0)
        {
            return 0;
        }

        var startIndex = (_written - count) % _data.Length;
        var start = (int)startIndex;
        var first = Math.Min(count, _data.Length - start);
        _data.AsSpan(start, first).CopyTo(destination);
        _data.AsSpan(0, count - first).CopyTo(destination[first..]);
        return count;
    }

    public void Clear() => _written = 0;
}
