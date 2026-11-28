namespace PhosphorForge.Core.Engine;

/// <summary>
/// Messwerte, die der Audio-Thread schreibt und die UI liest (nur atomare float-Felder, keine Locks).
/// </summary>
public sealed class EngineMeters
{
    private float _peakLeft;
    private float _peakRight;
    private float _cpuLoad;
    private long _renderedFrames;
    private int _dropouts;

    /// <summary>Spitzenpegel links (0..1, mit Abklingen).</summary>
    public float PeakLeft => Volatile.Read(ref _peakLeft);

    /// <summary>Spitzenpegel rechts (0..1, mit Abklingen).</summary>
    public float PeakRight => Volatile.Read(ref _peakRight);

    /// <summary>Anteil der Callback-Zeit am verfügbaren Zeitbudget (0..1+, geglättet).</summary>
    public float CpuLoad => Volatile.Read(ref _cpuLoad);

    /// <summary>Insgesamt erzeugte Frames seit dem Start.</summary>
    public long RenderedFrames => Volatile.Read(ref _renderedFrames);

    /// <summary>Anzahl Blöcke, in denen das Zeitbudget überschritten wurde.</summary>
    public int Overloads => Volatile.Read(ref _dropouts);

    internal void Publish(float peakL, float peakR, float cpuLoad, long frames, bool overload)
    {
        Volatile.Write(ref _peakLeft, peakL);
        Volatile.Write(ref _peakRight, peakR);
        Volatile.Write(ref _cpuLoad, cpuLoad);
        Volatile.Write(ref _renderedFrames, frames);
        if (overload)
        {
            Interlocked.Increment(ref _dropouts);
        }
    }

    internal void Reset()
    {
        Publish(0, 0, 0, 0, false);
        Volatile.Write(ref _dropouts, 0);
    }
}
