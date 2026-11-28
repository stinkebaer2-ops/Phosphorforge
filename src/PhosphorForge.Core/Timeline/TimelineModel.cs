namespace PhosphorForge.Core.Timeline;

/// <summary>Kurvenform von einem Automationspunkt zum nächsten.</summary>
public enum AutomationCurve
{
    Linear,

    /// <summary>Weich (S-Kurve: langsam los, langsam an).</summary>
    Ease,

    /// <summary>Stufe: Wert bleibt bis zum nächsten Punkt stehen.</summary>
    Step,
}

/// <summary>Was eine Automationsspur steuert.</summary>
public enum AutomationTargetKind
{
    /// <summary>Ein Parameter einer Shape (<see cref="AutomationLane.ShapeId"/>, <see cref="AutomationLane.Key"/>).</summary>
    ShapeParam,

    /// <summary>Makro 1–8 (<see cref="AutomationLane.Index"/> 0–7) – darüber lässt sich alles Modulierbare steuern.</summary>
    Macro,

    /// <summary>Tonhöhe des Dauertons in Hz.</summary>
    DroneFrequency,

    /// <summary>Bildgröße 0..1.</summary>
    Size,

    /// <summary>Master-Lautstärke 0..1.</summary>
    Volume,
}

/// <summary>Ein Punkt einer Automationsspur. Der Wert ist auf den Bereich des Ziels normiert (0..1).</summary>
public sealed class AutomationPoint
{
    public double Beat { get; set; }

    public double Value { get; set; }

    /// <summary>Verlauf vom diesem Punkt bis zum nächsten.</summary>
    public AutomationCurve Curve { get; set; }
}

/// <summary>Eine Automationsspur.</summary>
public sealed class AutomationLane
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public AutomationTargetKind Kind { get; set; }

    public Guid ShapeId { get; set; }

    public string? Key { get; set; }

    public int Index { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>Nach Beat sortiert (wird von <see cref="Sort"/> sichergestellt).</summary>
    public List<AutomationPoint> Points { get; set; } = [];

    public void Sort() => Points.Sort((a, b) => a.Beat.CompareTo(b.Beat));

    /// <summary>Normierter Wert (0..1) an einer Stelle; null, wenn die Spur keine Punkte hat.</summary>
    public double? Evaluate(double beat)
    {
        var p = Points;
        if (p.Count == 0)
        {
            return null;
        }

        if (beat <= p[0].Beat)
        {
            return p[0].Value;
        }

        if (beat >= p[^1].Beat)
        {
            return p[^1].Value;
        }

        // Binärsuche: letzter Punkt mit Beat <= beat.
        int lo = 0, hi = p.Count - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) >> 1;
            if (p[mid].Beat <= beat)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        var a = p[lo];
        var b = p[hi];
        var span = b.Beat - a.Beat;
        var t = span <= 1e-12 ? 1 : (beat - a.Beat) / span;
        t = a.Curve switch
        {
            AutomationCurve.Step => 0,
            AutomationCurve.Ease => t * t * (3 - (2 * t)),
            _ => t,
        };
        return a.Value + ((b.Value - a.Value) * t);
    }
}

/// <summary>Eine Note der Piano-Roll (Zeiten in Beats/Vierteln).</summary>
public sealed class NoteEvent
{
    public double Start { get; set; }

    public double Length { get; set; } = 1;

    public int Note { get; set; } = 60;

    public double Velocity { get; set; } = 0.8;

    [System.Text.Json.Serialization.JsonIgnore]
    public double End => Start + Length;
}

/// <summary>Arrangement: Tempo, Takt, Länge, Loop, Noten und Automation.</summary>
public sealed class TimelineModel
{
    public double Bpm { get; set; } = 120;

    public int BeatsPerBar { get; set; } = 4;

    /// <summary>Länge des Stücks in Beats.</summary>
    public double LengthBeats { get; set; } = 32;

    public bool LoopEnabled { get; set; } = true;

    public double LoopStart { get; set; }

    public double LoopEnd { get; set; } = 16;

    public List<NoteEvent> Notes { get; set; } = [];

    public List<AutomationLane> Lanes { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public double SecondsPerBeat => 60.0 / Math.Clamp(Bpm, 20, 400);
}
