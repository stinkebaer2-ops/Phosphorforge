namespace PhosphorForge.Core.Engine;

/// <summary>Werte, die pro Sample an die Szene gereicht werden (Zeit, Tonhöhe, Modulationsquellen).</summary>
public struct SampleContext
{
    /// <summary>Laufzeit in Sekunden seit Start der Engine.</summary>
    public double Time;

    /// <summary>Ortszeit in Sekunden seit Mitternacht (läuft mit dem Audio weiter).</summary>
    public double Clock;

    /// <summary>Aktuelle Wiederholfrequenz in Hz.</summary>
    public double Freq;

    /// <summary>MIDI-Notennummer (0..127, gebrochen bei Glide/Pitch-Bend).</summary>
    public double Note;

    /// <summary>Anschlagstärke 0..1.</summary>
    public double Velocity;

    /// <summary>Hüllkurve 0..1.</summary>
    public double Env;

    public Values4 Lfo;

    public Values8 Macro;

    /// <summary>Live-Modulation der Shape-Transforms (Abschnitt × 5 + Parameter), siehe <see cref="Modulation.ShapeLiveParam"/>.</summary>
    public double[]? ShapeMods;

    /// <summary>true, wenn <see cref="ShapeMods"/> gerade benutzt wird.</summary>
    public bool HasShapeMods;

    [System.Runtime.CompilerServices.InlineArray(4)]
    public struct Values4
    {
        private double _e0;
    }

    [System.Runtime.CompilerServices.InlineArray(8)]
    public struct Values8
    {
        private double _e0;
    }
}

/// <summary>
/// Unveränderliche, fertig vorbereitete Szene für den Audio-Thread.
/// <see cref="Sample"/> wird pro Sample aufgerufen und darf weder allokieren noch werfen.
/// </summary>
public abstract class CompiledScene
{
    /// <summary>Liefert den Punkt bei Zyklusphase <paramref name="phase"/> ∈ [0, 1) im Bereich etwa [-1, 1].</summary>
    public abstract void Sample(double phase, ref readonly SampleContext context, out float x, out float y);
}

/// <summary>Stille: Strahl in der Mitte.</summary>
public sealed class EmptyScene : CompiledScene
{
    public static EmptyScene Instance { get; } = new();

    public override void Sample(double phase, ref readonly SampleContext context, out float x, out float y)
    {
        x = 0;
        y = 0;
    }
}

/// <summary>Einheitskreis, analytisch (konstante Strahlgeschwindigkeit, ideal für den Einstieg).</summary>
public sealed class CircleScene : CompiledScene
{
    public static CircleScene Instance { get; } = new();

    public override void Sample(double phase, ref readonly SampleContext context, out float x, out float y)
    {
        var a = phase * (2.0 * Math.PI);
        x = (float)Math.Cos(a);
        y = (float)Math.Sin(a);
    }
}
