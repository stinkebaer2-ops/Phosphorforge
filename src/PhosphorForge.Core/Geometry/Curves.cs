using System.Numerics;

namespace PhosphorForge.Core.Geometry;

/// <summary>Hilfsfunktionen zum Erzeugen von Polylinien aus Kurven.</summary>
public static class Curves
{
    /// <summary>Tastet eine Parameterkurve gleichmäßig in t ab.</summary>
    public static Polyline Parametric(Func<double, Vector2> f, double t0, double t1, int segments, bool closed)
    {
        segments = Math.Max(1, segments);
        var count = closed ? segments : segments + 1;
        var pts = new Vector2[count];
        for (var i = 0; i < count; i++)
        {
            pts[i] = f(t0 + ((t1 - t0) * i / segments));
        }

        return new Polyline(pts, closed);
    }

    /// <summary>Kubische Bezier-Kurve, adaptiv nach Toleranz unterteilt (ohne Startpunkt).</summary>
    public static void CubicBezier(List<Vector2> output, Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float tolerance = 0.002f, int depth = 0)
    {
        // Flach genug? Abstand der Kontrollpunkte zur Sehne prüfen.
        var d1 = DistanceToLine(p1, p0, p3);
        var d2 = DistanceToLine(p2, p0, p3);
        if (depth >= 12 || Math.Max(d1, d2) <= tolerance)
        {
            output.Add(p3);
            return;
        }

        var p01 = (p0 + p1) * 0.5f;
        var p12 = (p1 + p2) * 0.5f;
        var p23 = (p2 + p3) * 0.5f;
        var p012 = (p01 + p12) * 0.5f;
        var p123 = (p12 + p23) * 0.5f;
        var mid = (p012 + p123) * 0.5f;
        CubicBezier(output, p0, p01, p012, mid, tolerance, depth + 1);
        CubicBezier(output, mid, p123, p23, p3, tolerance, depth + 1);
    }

    /// <summary>Quadratische Bezier-Kurve (ohne Startpunkt).</summary>
    public static void QuadraticBezier(List<Vector2> output, Vector2 p0, Vector2 c, Vector2 p1, float tolerance = 0.002f) =>
        CubicBezier(output, p0, p0 + ((c - p0) * (2f / 3f)), p1 + ((c - p1) * (2f / 3f)), p1, tolerance);

    /// <summary>Glättet einen Punktzug (Chaikin), z. B. für Freihand-Zeichnungen.</summary>
    public static List<Vector2> Chaikin(IReadOnlyList<Vector2> points, int iterations, bool closed)
    {
        var current = points.ToList();
        for (var it = 0; it < iterations && current.Count > 2; it++)
        {
            var next = new List<Vector2>(current.Count * 2);
            var n = current.Count;
            var segs = closed ? n : n - 1;
            if (!closed)
            {
                next.Add(current[0]);
            }

            for (var i = 0; i < segs; i++)
            {
                var a = current[i];
                var b = current[(i + 1) % n];
                next.Add((a * 0.75f) + (b * 0.25f));
                next.Add((a * 0.25f) + (b * 0.75f));
            }

            if (!closed)
            {
                next.Add(current[^1]);
            }

            current = next;
        }

        return current;
    }

    /// <summary>Entfernt Punkte, die näher als <paramref name="minDistance"/> am Vorgänger liegen.</summary>
    public static List<Vector2> Simplify(IReadOnlyList<Vector2> points, float minDistance)
    {
        var result = new List<Vector2>(points.Count);
        foreach (var p in points)
        {
            if (result.Count == 0 || Vector2.Distance(result[^1], p) >= minDistance)
            {
                result.Add(p);
            }
        }

        if (points.Count > 1 && result.Count == 1)
        {
            result.Add(points[^1]);
        }

        return result;
    }

    private static float DistanceToLine(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var len = ab.Length();
        if (len < 1e-9f)
        {
            return Vector2.Distance(p, a);
        }

        return MathF.Abs((ab.X * (a.Y - p.Y)) - ((a.X - p.X) * ab.Y)) / len;
    }
}
