namespace PhosphorForge.Core.Engine;

/// <summary>
/// Unveränderlicher Stereo-Audiopuffer (L = X, R = Y) in seiner Original-Samplerate – z. B. eine
/// importierte WAV/MP3/FLAC-Datei. Der Audio-Thread liest ihn mit 4-Punkt-Hermite-Interpolation,
/// daher muss beim Wechsel der Ausgabe-Samplerate nichts neu berechnet werden.
/// </summary>
public sealed class AudioClip
{
    public AudioClip(float[] interleaved, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(interleaved);
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        Interleaved = interleaved;
        SampleRate = sampleRate;
        Frames = interleaved.Length / 2;
    }

    public float[] Interleaved { get; }

    public int SampleRate { get; }

    public int Frames { get; }

    public double DurationSeconds => (double)Frames / SampleRate;

    /// <summary>Wert an Zeitpunkt <paramref name="seconds"/>; außerhalb der Datei Stille. Allokationsfrei.</summary>
    public void Sample(double seconds, out float x, out float y)
    {
        var pos = seconds * SampleRate;
        if (!(pos >= 0) || pos > Frames - 1)
        {
            x = 0;
            y = 0;
            return;
        }

        var i = (int)pos;
        var t = (float)(pos - i);
        var d = Interleaved;
        var last = Frames - 1;
        var i0 = Math.Max(i - 1, 0) * 2;
        var i1 = i * 2;
        var i2 = Math.Min(i + 1, last) * 2;
        var i3 = Math.Min(i + 2, last) * 2;
        x = Hermite(d[i0], d[i1], d[i2], d[i3], t);
        y = Hermite(d[i0 + 1], d[i1 + 1], d[i2 + 1], d[i3 + 1], t);
    }

    private static float Hermite(float a, float b, float c, float d, float t)
    {
        var c1 = 0.5f * (c - a);
        var c2 = a - (2.5f * b) + (2f * c) - (0.5f * d);
        var c3 = (0.5f * (d - a)) + (1.5f * (b - c));
        return (((((c3 * t) + c2) * t) + c1) * t) + b;
    }
}
