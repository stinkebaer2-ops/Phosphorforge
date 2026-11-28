using System.Numerics;

namespace PhosphorForge.Core.Geometry;

/// <summary>Zusammenhängender Strahlzug aus Punkten. Bei <see cref="Closed"/> wird zum Startpunkt zurückgezeichnet.</summary>
public sealed class Polyline
{
    public Polyline(IEnumerable<Vector2> points, bool closed = false)
    {
        Points = [.. points];
        Closed = closed && Points.Count > 2;
    }

    public List<Vector2> Points { get; }

    public bool Closed { get; }

    public Vector2 Start => Points[0];

    /// <summary>Endpunkt des Strahls (bei geschlossenen Zügen wieder der Start).</summary>
    public Vector2 End => Closed ? Points[0] : Points[^1];

    public float Length
    {
        get
        {
            float len = 0;
            for (var i = 1; i < Points.Count; i++)
            {
                len += Vector2.Distance(Points[i - 1], Points[i]);
            }

            if (Closed)
            {
                len += Vector2.Distance(Points[^1], Points[0]);
            }

            return len;
        }
    }

    public Polyline Reversed() => new(Enumerable.Reverse(Points), Closed);

    public Polyline Transformed(Matrix3x2 m) => new(Points.Select(p => Vector2.Transform(p, m)), Closed);

    /// <summary>Alle Punkte inklusive Schlusspunkt bei geschlossenen Zügen.</summary>
    public IEnumerable<Vector2> DrawPoints()
    {
        foreach (var p in Points)
        {
            yield return p;
        }

        if (Closed)
        {
            yield return Points[0];
        }
    }
}

/// <summary>Menge von Strahlzügen, die zusammen eine Shape bilden.</summary>
public sealed class PathSet
{
    public PathSet()
    {
    }

    public PathSet(IEnumerable<Polyline> paths) => Paths.AddRange(paths.Where(p => p.Points.Count > 0));

    public List<Polyline> Paths { get; } = [];

    public float TotalLength => Paths.Sum(p => p.Length);

    public bool IsEmpty => Paths.Count == 0;

    public PathSet Transformed(Matrix3x2 m) => new(Paths.Select(p => p.Transformed(m)));

    public static PathSet Single(Polyline p) => new([p]);
}
