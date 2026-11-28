namespace PhosphorForge.Core.Dsp;

/// <summary>
/// Halbband-FIR-Dezimator 2:1. Jeder zweite Koeffizient ist null, daher wird nur die Hälfte gerechnet.
/// Entfernt Anteile oberhalb der neuen Nyquist-Frequenz, bevor halbiert wird (Anti-Aliasing für das
/// intern überabgetastete Signal). Struct-artig sparsam: keine Allokation nach dem Konstruktor.
/// </summary>
public sealed class HalfbandDecimator
{
    private readonly double[] _oddTaps;   // Koeffizienten an ungeraden Abständen zur Mitte (symmetrisch)
    private readonly int _half;           // Anzahl Taps auf einer Seite der Mitte
    private readonly double[] _history;   // doppelt lange Verzögerungsleitung (vermeidet Modulo)
    private readonly int _length;
    private int _pos;

    /// <param name="sideTaps">Anzahl von null verschiedener Taps pro Seite (mehr = steiler, mehr Latenz).</param>
    public HalfbandDecimator(int sideTaps = 12)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sideTaps, 2);
        _half = (2 * sideTaps) - 1;          // größter (ungerader) Abstand zur Mitte
        _length = (2 * _half) + 1;
        _history = new double[2 * _length];
        _oddTaps = new double[sideTaps];

        // Gefensterter Sinc (Blackman-Harris) mit Grenzfrequenz bei 1/4 der Eingangsrate.
        double sum = 0.5;
        for (var k = 0; k < sideTaps; k++)
        {
            var n = (2 * k) + 1;
            var sinc = Math.Sin(Math.PI * n / 2) / (Math.PI * n);
            var w = BlackmanHarris(n + _half, _length);
            _oddTaps[k] = sinc * w;
            sum += 2 * _oddTaps[k];
        }

        // Auf Gleichverstärkung 1 normieren.
        var norm = 1.0 / sum;
        for (var k = 0; k < sideTaps; k++)
        {
            _oddTaps[k] *= norm;
        }

        CenterTap = 0.5 * norm;
    }

    public double CenterTap { get; }

    /// <summary>Gruppenlaufzeit in Ausgangs-Samples (Eingangslatenz / 2).</summary>
    public double LatencyOutputSamples => _half / 2.0;

    /// <summary>Nimmt zwei Eingangs-Samples und liefert ein Ausgangs-Sample.</summary>
    public double Process(double a, double b)
    {
        Push(a);
        Push(b);
        // Neuester Wert liegt bei _pos - 1; Mitte des Filters liegt _half Samples davor.
        var newest = _pos - 1 + _length;
        var center = newest - _half;
        var h = _history;
        var acc = CenterTap * h[center];
        for (var k = 0; k < _oddTaps.Length; k++)
        {
            var o = (2 * k) + 1;
            acc += _oddTaps[k] * (h[center - o] + h[center + o]);
        }

        return acc;
    }

    public void Reset()
    {
        Array.Clear(_history);
        _pos = 0;
    }

    private void Push(double x)
    {
        _history[_pos] = x;
        _history[_pos + _length] = x;
        _pos++;
        if (_pos >= _length)
        {
            _pos = 0;
        }
    }

    private static double BlackmanHarris(int n, int length)
    {
        var x = Math.Tau * n / (length - 1);
        return 0.35875 - (0.48829 * Math.Cos(x)) + (0.14128 * Math.Cos(2 * x)) - (0.01168 * Math.Cos(3 * x));
    }
}
