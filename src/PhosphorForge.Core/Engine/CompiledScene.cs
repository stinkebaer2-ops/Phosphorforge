namespace PhosphorForge.Core.Engine;

/// <summary>
/// Unveränderliche, fertig vorbereitete Szene für den Audio-Thread.
/// <see cref="Sample"/> wird pro Sample aufgerufen und darf weder allokieren noch werfen.
/// </summary>
public abstract class CompiledScene
{
    /// <summary>Liefert den Punkt bei Zyklusphase <paramref name="phase"/> ∈ [0, 1) im Bereich etwa [-1, 1].</summary>
    public abstract void Sample(double phase, out float x, out float y);
}

/// <summary>Stille: Strahl in der Mitte.</summary>
public sealed class EmptyScene : CompiledScene
{
    public static EmptyScene Instance { get; } = new();

    public override void Sample(double phase, out float x, out float y)
    {
        x = 0;
        y = 0;
    }
}

/// <summary>Einheitskreis, analytisch (konstante Strahlgeschwindigkeit, ideal für den Einstieg).</summary>
public sealed class CircleScene : CompiledScene
{
    public static CircleScene Instance { get; } = new();

    public override void Sample(double phase, out float x, out float y)
    {
        var a = phase * (2.0 * Math.PI);
        x = (float)Math.Cos(a);
        y = (float)Math.Sin(a);
    }
}
