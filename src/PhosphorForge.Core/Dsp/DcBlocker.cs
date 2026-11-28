namespace PhosphorForge.Core.Dsp;

/// <summary>
/// DC-Blocker (Hochpass 1. Ordnung, y[n] = x[n] - x[n-1] + R*y[n-1]).
/// Entfernt Gleichanteile, die Lautsprecher belasten und das Bild verschieben.
/// </summary>
public struct DcBlocker
{
    private float _x1;
    private float _y1;
    private float _r;

    /// <param name="cutoffHz">Eckfrequenz; 5 Hz verschiebt das Bild kaum, entfernt aber DC zuverlässig.</param>
    public DcBlocker(double cutoffHz, int sampleRate)
    {
        _x1 = 0;
        _y1 = 0;
        _r = (float)Math.Exp(-2.0 * Math.PI * cutoffHz / sampleRate);
    }

    public float Process(float x)
    {
        var y = x - _x1 + (_r * _y1);
        _x1 = x;
        // Denormals verhindern
        _y1 = Math.Abs(y) < 1e-20f ? 0f : y;
        return y;
    }

    public void Reset()
    {
        _x1 = 0;
        _y1 = 0;
    }
}
