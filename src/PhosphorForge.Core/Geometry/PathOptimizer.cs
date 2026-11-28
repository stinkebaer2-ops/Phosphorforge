using System.Numerics;

namespace PhosphorForge.Core.Geometry;

/// <summary>
/// Optimiert die Zeichenreihenfolge mehrerer Strahlzüge, damit die Sprünge dazwischen möglichst kurz sind:
/// Nearest-Neighbor-Start, danach 2-opt (inklusive Richtungsumkehr der Teilzüge). Geschlossene Züge werden
/// zusätzlich so „gedreht“, dass sie am nächstgelegenen Punkt beginnen.
/// Die Reihenfolge ist zyklisch, weil das Bild endlos wiederholt wird.
/// </summary>
public static class PathOptimizer
{
    /// <summary>Summe aller Sprungweiten (inklusive Rücksprung zum Anfang).</summary>
    public static float JumpLength(IReadOnlyList<Polyline> paths)
    {
        if (paths.Count == 0)
        {
            return 0;
        }

        float sum = 0;
        for (var i = 0; i < paths.Count; i++)
        {
            sum += Vector2.Distance(paths[i].End, paths[(i + 1) % paths.Count].Start);
        }

        return sum;
    }

    public static List<Polyline> Optimize(IReadOnlyList<Polyline> input, int maxPasses = 50)
    {
        var paths = input.Where(p => p.Points.Count > 0).ToList();
        if (paths.Count <= 1)
        {
            return paths;
        }

        var tour = NearestNeighbor(paths);
        TwoOpt(tour, maxPasses);
        var result = tour.Select(t => t.Reversed ? t.Path.Reversed() : t.Path).ToList();
        return RotateClosedPaths(result);
    }

    private static List<Entry> NearestNeighbor(List<Polyline> paths)
    {
        var used = new bool[paths.Count];
        var tour = new List<Entry>(paths.Count);
        // Mit dem längsten Zug beginnen: er dominiert das Bild, Sprünge davor/danach fallen weniger auf.
        var first = 0;
        for (var i = 1; i < paths.Count; i++)
        {
            if (paths[i].Length > paths[first].Length)
            {
                first = i;
            }
        }

        used[first] = true;
        tour.Add(new Entry(paths[first], false));
        var cursor = paths[first].End;
        for (var step = 1; step < paths.Count; step++)
        {
            var best = -1;
            var bestRev = false;
            var bestD = float.MaxValue;
            for (var i = 0; i < paths.Count; i++)
            {
                if (used[i])
                {
                    continue;
                }

                var d = Vector2.DistanceSquared(cursor, paths[i].Start);
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                    bestRev = false;
                }

                if (!paths[i].Closed)
                {
                    d = Vector2.DistanceSquared(cursor, paths[i].Points[^1]);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = i;
                        bestRev = true;
                    }
                }
            }

            used[best] = true;
            var e = new Entry(paths[best], bestRev);
            tour.Add(e);
            cursor = e.End;
        }

        return tour;
    }

    private static void TwoOpt(List<Entry> tour, int maxPasses)
    {
        var n = tour.Count;
        if (n < 3)
        {
            return;
        }

        for (var pass = 0; pass < maxPasses; pass++)
        {
            var improved = false;
            for (var i = 0; i < n - 1; i++)
            {
                for (var j = i + 1; j < n; j++)
                {
                    if (i == 0 && j == n - 1)
                    {
                        continue; // ganze Tour umdrehen ändert nichts
                    }

                    // Kanten: (i-1 → i) und (j → j+1); nach Umkehr von [i..j]: (i-1 → j') und (i' → j+1)
                    var prev = tour[(i - 1 + n) % n];
                    var next = tour[(j + 1) % n];
                    var a = tour[i];
                    var b = tour[j];
                    var before = Vector2.Distance(prev.End, a.Start) + Vector2.Distance(b.End, next.Start);
                    var after = Vector2.Distance(prev.End, b.End) + Vector2.Distance(a.Start, next.Start);
                    if (after < before - 1e-6f)
                    {
                        Reverse(tour, i, j);
                        improved = true;
                    }
                }
            }

            if (!improved)
            {
                break;
            }
        }
    }

    private static void Reverse(List<Entry> tour, int i, int j)
    {
        while (i < j)
        {
            (tour[i], tour[j]) = (tour[j].Flip(), tour[i].Flip());
            i++;
            j--;
        }

        if (i == j)
        {
            tour[i] = tour[i].Flip();
        }
    }

    private static List<Polyline> RotateClosedPaths(List<Polyline> paths)
    {
        var n = paths.Count;
        for (var i = 0; i < n; i++)
        {
            var p = paths[i];
            if (!p.Closed)
            {
                continue;
            }

            var prevEnd = paths[(i - 1 + n) % n].End;
            var best = 0;
            var bestD = float.MaxValue;
            for (var k = 0; k < p.Points.Count; k++)
            {
                var d = Vector2.DistanceSquared(prevEnd, p.Points[k]);
                if (d < bestD)
                {
                    bestD = d;
                    best = k;
                }
            }

            if (best != 0)
            {
                paths[i] = new Polyline(p.Points.Skip(best).Concat(p.Points.Take(best)), true);
            }
        }

        return paths;
    }

    private readonly record struct Entry(Polyline Path, bool Reversed)
    {
        public Vector2 Start => Reversed ? Path.End : Path.Start;

        public Vector2 End => Reversed ? Path.Start : Path.End;

        public Entry Flip() => Path.Closed ? this : this with { Reversed = !Reversed };
    }
}
