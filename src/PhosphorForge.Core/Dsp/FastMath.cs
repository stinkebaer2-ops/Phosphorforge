namespace PhosphorForge.Core.Dsp;

/// <summary>
/// Schnelle Funktionen für den Audio-Pfad. Sinus/Kosinus (Effekte, Bild-Drehung, LFOs): Viertelperioden-Reduktion plus
/// Taylor-Polynom bis Grad 9/10: Fehler unter 1e-8 – weit unter der Auflösung von float-Samples – bei einem
/// Bruchteil der Kosten von Math.Sin + Math.Cos. Liefert auf jeder Plattform bitgleiche Werte.
/// </summary>
public static class FastMath
{
    private const double HalfPi = Math.PI / 2;

    /// <summary>sin/cos von 2π·<paramref name="turns"/>.</summary>
    public static void SinCosTurns(double turns, out double sin, out double cos)
    {
        if (!double.IsFinite(turns))
        {
            sin = 0;
            cos = 1;
            return;
        }

        var quarters = turns * 4;
        var q = Math.Round(quarters);
        var x = (quarters - q) * HalfPi; // |x| ≤ π/4
        var x2 = x * x;
        var s = x * (1 + (x2 * (-1.0 / 6 + (x2 * (1.0 / 120 + (x2 * (-1.0 / 5040 + (x2 * (1.0 / 362880)))))))));
        var c = 1 + (x2 * (-0.5 + (x2 * (1.0 / 24 + (x2 * (-1.0 / 720 + (x2 * (1.0 / 40320 + (x2 * (-1.0 / 3628800))))))))));
        switch ((long)q & 3)
        {
            case 0:
                sin = s;
                cos = c;
                break;
            case 1:
                sin = c;
                cos = -s;
                break;
            case 2:
                sin = -s;
                cos = -c;
                break;
            default:
                sin = -c;
                cos = s;
                break;
        }
    }

    /// <summary>sin/cos eines Winkels im Bogenmaß.</summary>
    public static void SinCos(double radians, out double sin, out double cos) => SinCosTurns(radians * (1 / Math.Tau), out sin, out cos);

    /// <summary>
    /// tanh als Kettenbruch (Lambert, 7. Ordnung), begrenzt auf ±1. Fehler unter 2e-4 über den ganzen
    /// Bereich, unter 1e-6 für |x| &lt; 3 – für die Sättigung nicht hörbar, aber etwa dreimal so schnell.
    /// </summary>
    public static float Tanh(float x)
    {
        if (x > 4.97f)
        {
            return 1f;
        }

        if (x < -4.97f)
        {
            return -1f;
        }

        var x2 = x * x;
        var a = x * (135135f + (x2 * (17325f + (x2 * (378f + x2)))));
        var b = 135135f + (x2 * (62370f + (x2 * (3150f + (28f * x2)))));
        return a / b;
    }

    /// <summary>Sinus im Bogenmaß (auch für Formeln).</summary>
    public static double Sin(double radians)
    {
        SinCos(radians, out var s, out _);
        return s;
    }

    /// <summary>Kosinus im Bogenmaß (auch für Formeln).</summary>
    public static double Cos(double radians)
    {
        SinCos(radians, out _, out var c);
        return c;
    }

    /// <summary>sin(2π·<paramref name="turns"/>).</summary>
    public static double SinTurns(double turns)
    {
        SinCosTurns(turns, out var s, out _);
        return s;
    }
}
