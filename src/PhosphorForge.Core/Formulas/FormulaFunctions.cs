namespace PhosphorForge.Core.Formulas;

/// <summary>Eingebaute Formelfunktionen. Alle sind reine Funktionen ohne Allokation.</summary>
public static class FormulaFunctions
{
    /// <summary>Bruchteil (x − floor(x)), immer in [0, 1).</summary>
    public static double Frac(double x) => x - Math.Floor(x);

    /// <summary>Sägezahn mit Periode 1, Bereich [−1, 1].</summary>
    public static double Saw(double x) => (2.0 * Frac(x)) - 1.0;

    /// <summary>Dreieck mit Periode 1, Bereich [−1, 1], beginnt bei −1.</summary>
    public static double Tri(double x) => 1.0 - (4.0 * Math.Abs(Frac(x) - 0.5));

    /// <summary>Rechteck mit Periode 1: +1 in der ersten, −1 in der zweiten Hälfte.</summary>
    public static double Square(double x) => Frac(x) < 0.5 ? 1.0 : -1.0;

    public static double Clamp(double x, double lo, double hi) => x < lo ? lo : (x > hi ? hi : x);

    public static double Lerp(double a, double b, double t) => a + ((b - a) * t);

    /// <summary>Glattes 1D-Wertrauschen in [−1, 1] (deterministisch, Periode 2^32).</summary>
    public static double Noise(double x)
    {
        var i = Math.Floor(x);
        var f = x - i;
        var a = Hash((long)i);
        var b = Hash((long)i + 1);
        var s = f * f * (3 - (2 * f)); // Smoothstep
        return a + ((b - a) * s);
    }

    private static double Hash(long n)
    {
        unchecked
        {
            var h = (ulong)n * 0x9E3779B97F4A7C15UL;
            h ^= h >> 31;
            h *= 0xBF58476D1CE4E5B9UL;
            h ^= h >> 27;
            return ((h >> 11) * (1.0 / (1UL << 53)) * 2.0) - 1.0;
        }
    }
}
