namespace PhosphorForge.Core.Dsp;

/// <summary>
/// Weicher Begrenzer: unterhalb der Schwelle linear (Bild bleibt unverzerrt), darüber
/// sanfte tanh-Kurve bis maximal ±1. Damit gibt es nie hartes Clipping am Ausgang.
/// </summary>
public static class SoftClipper
{
    public const float DefaultThreshold = 0.85f;

    public static float Process(float x, float threshold = DefaultThreshold)
    {
        var a = Math.Abs(x);
        if (a <= threshold)
        {
            return x;
        }

        if (float.IsNaN(x))
        {
            return 0f;
        }

        var range = 1f - threshold;
        var shaped = threshold + (range * MathF.Tanh((a - threshold) / range));
        return x < 0 ? -shaped : shaped;
    }
}
