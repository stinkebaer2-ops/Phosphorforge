namespace PhosphorForge.Core.Engine;

/// <summary>Transport-Zustand, den der Audio-Thread pro Block für die UI veröffentlicht (Abspielkopf).</summary>
public sealed class TransportState
{
    private double _position;
    private int _playing;

    /// <summary>Position in Beats.</summary>
    public double Position => Volatile.Read(ref _position);

    public bool IsPlaying => Volatile.Read(ref _playing) != 0;

    internal void Publish(double position, bool playing)
    {
        Volatile.Write(ref _position, position);
        Volatile.Write(ref _playing, playing ? 1 : 0);
    }
}
