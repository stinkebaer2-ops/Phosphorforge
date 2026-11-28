namespace PhosphorForge.Core.Dsp;

/// <summary>
/// Parameter-Glättung (One-Pole-Tiefpass auf dem Zielwert). Verhindert Klicks bei Parameteränderungen.
/// Struct ohne Allokation, für den Audio-Thread.
/// </summary>
public struct SmoothedValue
{
    private double _coefficient;

    public SmoothedValue(double initial, double smoothingMs, int sampleRate)
    {
        Current = initial;
        Target = initial;
        _coefficient = 0;
        Configure(smoothingMs, sampleRate);
    }

    public double Current { get; private set; }

    public double Target { get; set; }

    /// <summary>True, solange der Wert noch merklich vom Ziel abweicht.</summary>
    public readonly bool IsSmoothing => Math.Abs(Target - Current) > 1e-9;

    /// <summary>Setzt die Zeitkonstante (Zeit bis ~63 % des Sprungs).</summary>
    public void Configure(double smoothingMs, int sampleRate)
    {
        _coefficient = smoothingMs <= 0 ? 1.0 : 1.0 - Math.Exp(-1000.0 / (smoothingMs * sampleRate));
    }

    /// <summary>Springt sofort auf den Zielwert (z. B. beim Start).</summary>
    public void Snap(double value)
    {
        Target = value;
        Current = value;
    }

    /// <summary>Nächster geglätteter Wert (einmal pro Sample aufrufen).</summary>
    public double Next()
    {
        var c = Current + ((Target - Current) * _coefficient);
        // Denormals und endloses Annähern vermeiden.
        if (Math.Abs(Target - c) < 1e-12)
        {
            c = Target;
        }

        Current = c;
        return c;
    }
}
