using System.Numerics;

namespace PhosphorForge.Core.Geometry;

/// <summary>Einstellungen, wie ein Pfad in Zeit (= Strahlbewegung) umgesetzt wird.</summary>
public sealed record TimelineOptions
{
    /// <summary>Wie viel schneller Sprünge zwischen Zügen gezeichnet werden (1 = wie normale Linien, 8 = fast unsichtbar).</summary>
    public float BlankingSpeed { get; init; } = 6f;

    /// <summary>Ecken-Verweilen: Anteil zusätzlicher Zeit an scharfen Ecken (0 = aus, 1 = stark).</summary>
    public float CornerDwell { get; init; }

    /// <summary>Ab welchem Knickwinkel (Grad) ein Punkt als Ecke zählt.</summary>
    public float CornerAngleDegrees { get; init; } = 35f;

    /// <summary>Anteil des Zeichenwegs, ab dem gezeichnet wird (0..1).</summary>
    public float TraceStart { get; init; }

    /// <summary>Anteil des Zeichenwegs, bis zu dem gezeichnet wird (0..1).</summary>
    public float TraceEnd { get; init; } = 1f;
}

/// <summary>
/// Setzt Strahlzüge in eine Zeitachse um und tastet sie gleichmäßig in der Zeit ab (Lookup-Tabelle).
/// Gezeichnete Strecken bekommen Zeit proportional zur Bogenlänge (konstante Strahlgeschwindigkeit
/// → gleichmäßige Helligkeit). Sprünge bekommen weniger Zeit (Blanking), Ecken optional etwas mehr.
/// </summary>
public static class PathTimeline
{
    /// <summary>Schneidet den Zeichenweg auf [start, end] (Anteile der gezeichneten Gesamtlänge) zu.</summary>
    public static List<Polyline> Trim(IReadOnlyList<Polyline> paths, float start, float end)
    {
        start = Math.Clamp(start, 0f, 1f);
        end = Math.Clamp(end, 0f, 1f);
        if (start <= 0f && end >= 1f)
        {
            return [.. paths];
        }

        if (end <= start)
        {
            return [];
        }

        var total = paths.Sum(p => p.Length);
        var from = start * total;
        var to = end * total;
        var result = new List<Polyline>();
        float offset = 0;
        foreach (var path in paths)
        {
            var pts = path.DrawPoints().ToList();
            var current = new List<Vector2>();
            for (var i = 1; i < pts.Count; i++)
            {
                var a = pts[i - 1];
                var b = pts[i];
                var len = Vector2.Distance(a, b);
                var s0 = offset;
                var s1 = offset + len;
                offset = s1;
                if (s1 < from || s0 > to || len <= 0)
                {
                    continue;
                }

                var ta = Math.Clamp((from - s0) / len, 0f, 1f);
                var tb = Math.Clamp((to - s0) / len, 0f, 1f);
                var pa = Vector2.Lerp(a, b, ta);
                var pb = Vector2.Lerp(a, b, tb);
                if (current.Count == 0)
                {
                    current.Add(pa);
                }

                current.Add(pb);
            }

            if (current.Count > 1)
            {
                result.Add(new Polyline(current));
            }
        }

        return result;
    }

    /// <summary>
    /// Baut die Zeitachse und tastet sie mit <paramref name="lutSize"/> Punkten ab.
    /// <paramref name="nextStart"/>: Punkt, zu dem am Ende gesprungen wird (z. B. Start der nächsten Shape);
    /// null = zurück zum eigenen Anfang.
    /// </summary>
    public static Vector2[] BuildLut(IReadOnlyList<Polyline> paths, TimelineOptions options, int lutSize, Vector2? nextStart = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lutSize, 2);
        return SampleSegments(BuildSegments(paths, options, nextStart), lutSize);
    }

    /// <summary>Tastet eine fertige Segmentliste gleichmäßig in der Zeit ab.</summary>
    internal static Vector2[] SampleSegments(List<TimedSegment> segments, int lutSize)
    {
        var lut = new Vector2[lutSize];
        if (segments.Count == 0)
        {
            return lut;
        }

        var total = segments.Sum(s => s.Duration);
        if (total <= 0)
        {
            Array.Fill(lut, segments[0].A);
            return lut;
        }

        var seg = 0;
        double segStart = 0;
        for (var k = 0; k < lutSize; k++)
        {
            var time = total * k / lutSize;
            while (seg < segments.Count - 1 && segStart + segments[seg].Duration <= time)
            {
                segStart += segments[seg].Duration;
                seg++;
            }

            var s = segments[seg];
            var f = s.Duration > 0 ? (float)Math.Clamp((time - segStart) / s.Duration, 0, 1) : 0f;
            lut[k] = Vector2.Lerp(s.A, s.B, f);
        }

        return lut;
    }

    internal static List<TimedSegment> BuildSegments(IReadOnlyList<Polyline> paths, TimelineOptions options, Vector2? nextStart)
    {
        var segments = new List<TimedSegment>();
        var drawn = paths.Where(p => p.Points.Count > 0).ToList();
        if (drawn.Count == 0)
        {
            return segments;
        }

        var drawLength = drawn.Sum(p => p.Length);
        var blanking = Math.Max(1f, options.BlankingSpeed);
        // Verweilzeit pro Ecke als „gleichwertige Strecke“: bis zu 1 % des Gesamtwegs pro Ecke.
        var dwell = Math.Clamp(options.CornerDwell, 0f, 1f) * 0.01f * Math.Max(drawLength, 1e-3f);
        var cosThreshold = MathF.Cos(options.CornerAngleDegrees * MathF.PI / 180f);

        for (var pi = 0; pi < drawn.Count; pi++)
        {
            var pts = drawn[pi].DrawPoints().ToList();
            if (pts.Count == 1)
            {
                // Einzelner Punkt: kurz verweilen, damit er sichtbar ist.
                segments.Add(new TimedSegment(pts[0], pts[0], Math.Max(dwell, 0.002f * Math.Max(drawLength, 1f))));
            }

            for (var i = 1; i < pts.Count; i++)
            {
                var a = pts[i - 1];
                var b = pts[i];
                segments.Add(new TimedSegment(a, b, Vector2.Distance(a, b)));
                if (dwell > 0 && IsCorner(pts, i, drawn[pi].Closed, cosThreshold))
                {
                    segments.Add(new TimedSegment(b, b, dwell));
                }
            }

            var end = pts[^1];
            var target = pi + 1 < drawn.Count ? drawn[pi + 1].Start : nextStart ?? drawn[0].Start;
            var jump = Vector2.Distance(end, target);
            if (jump > 1e-6f)
            {
                segments.Add(new TimedSegment(end, target, jump / blanking));
            }
        }

        return segments;
    }

    private static bool IsCorner(List<Vector2> pts, int i, bool closed, float cosThreshold)
    {
        Vector2 prev, cur, next;
        if (i < pts.Count - 1)
        {
            prev = pts[i - 1];
            cur = pts[i];
            next = pts[i + 1];
        }
        else if (closed && pts.Count > 2)
        {
            prev = pts[i - 1];
            cur = pts[i];
            next = pts[1];
        }
        else
        {
            return false;
        }

        var d1 = cur - prev;
        var d2 = next - cur;
        var l1 = d1.Length();
        var l2 = d2.Length();
        if (l1 < 1e-6f || l2 < 1e-6f)
        {
            return false;
        }

        return Vector2.Dot(d1, d2) / (l1 * l2) < cosThreshold;
    }

    internal readonly record struct TimedSegment(Vector2 A, Vector2 B, double Duration);
}
