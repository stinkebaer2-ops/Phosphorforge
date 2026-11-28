namespace PhosphorForge.Rendering.Phosphor;

/// <summary>
/// Vorberechnetes, separierbares Gauß-Profil des Elektronenstrahls mit Subpixel-Phasen.
/// Jede Phase ist auf Summe 1 normiert, damit die deponierte Energie erhalten bleibt.
/// </summary>
internal sealed class BeamKernel
{
    public const int Phases = 16;

    public BeamKernel(float sigma)
    {
        Sigma = Math.Clamp(sigma, 0.35f, 12f);
        Radius = Math.Clamp((int)MathF.Ceiling(Sigma * 2f), 1, 24); // ±2σ enthält 95 % der Energie; Rest wird per Normierung erhalten
        Size = (2 * Radius) + 1;
        Weights = new float[Phases * Size];
        var inv = 1f / (2f * Sigma * Sigma);
        for (var p = 0; p < Phases; p++)
        {
            var frac = (p + 0.5f) / Phases; // Position des Strahls innerhalb des Pixels
            float sum = 0;
            for (var i = 0; i < Size; i++)
            {
                var d = (i - Radius) + 0.5f - frac; // Abstand Pixelmitte ↔ Strahl
                var w = MathF.Exp(-d * d * inv);
                Weights[(p * Size) + i] = w;
                sum += w;
            }

            for (var i = 0; i < Size; i++)
            {
                Weights[(p * Size) + i] /= sum;
            }
        }
    }

    public float Sigma { get; }

    public int Radius { get; }

    public int Size { get; }

    /// <summary>[Phase * Size + i]</summary>
    public float[] Weights { get; }
}
