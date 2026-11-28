using System.Numerics;

namespace PhosphorForge.Core.Meshes;

/// <summary>
/// Plant die Strahlzüge für ein Drahtgitter: jede Kante genau einmal, möglichst wenige Sprünge.
/// <para>
/// Verfahren: Ein Graph lässt sich genau dann in einem Zug zeichnen, wenn alle Knoten geraden Grad
/// haben. Knoten mit ungeradem Grad werden daher paarweise (räumlich nächster Partner) durch
/// „virtuelle“ Kanten verbunden. Danach liefert der Algorithmus von Hierholzer einen Rundweg über alle
/// Kanten; an den virtuellen Kanten wird er aufgeschnitten – dort springt der Strahl. Das ergibt pro
/// zusammenhängendem Teil höchstens (ungerade Knoten / 2) Züge, das theoretische Minimum.
/// </para>
/// </summary>
public static class StrokePlanner
{
    /// <summary>Ein Strahlzug als Folge von Eckpunkt-Indizes. Geschlossen = Ende gleich Anfang.</summary>
    public sealed record Trail(IReadOnlyList<int> Vertices)
    {
        public bool IsClosed => Vertices.Count > 2 && Vertices[0] == Vertices[^1];
    }

    public static List<Trail> Plan(WireMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        var n = mesh.Vertices.Count;
        var from = new List<int>(mesh.Edges.Count);
        var to = new List<int>(mesh.Edges.Count);
        var isVirtual = new List<bool>(mesh.Edges.Count);
        var degree = new int[n];
        foreach (var e in mesh.Edges)
        {
            if (e.A == e.B || (uint)e.A >= (uint)n || (uint)e.B >= (uint)n)
            {
                continue;
            }

            from.Add(e.A);
            to.Add(e.B);
            isVirtual.Add(false);
            degree[e.A]++;
            degree[e.B]++;
        }

        // 1. Ungerade Knoten paaren (gierig, nächster Nachbar im Raum).
        var odd = new List<int>();
        for (var i = 0; i < n; i++)
        {
            if ((degree[i] & 1) == 1)
            {
                odd.Add(i);
            }
        }

        var paired = new bool[odd.Count];
        for (var i = 0; i < odd.Count; i++)
        {
            if (paired[i])
            {
                continue;
            }

            var best = -1;
            var bestD = float.MaxValue;
            var p = mesh.Vertices[odd[i]];
            for (var j = i + 1; j < odd.Count; j++)
            {
                if (paired[j])
                {
                    continue;
                }

                var d = Vector3.DistanceSquared(p, mesh.Vertices[odd[j]]);
                if (d < bestD)
                {
                    bestD = d;
                    best = j;
                }
            }

            if (best < 0)
            {
                break; // kann bei korrektem Graph nicht passieren (Anzahl ungerader Knoten ist gerade)
            }

            paired[i] = paired[best] = true;
            from.Add(odd[i]);
            to.Add(odd[best]);
            isVirtual.Add(true);
        }

        // 2. Adjazenzlisten (Kanten-Id, Nachbar).
        var adj = new List<(int Edge, int Other)>[n];
        for (var i = 0; i < n; i++)
        {
            adj[i] = [];
        }

        for (var e = 0; e < from.Count; e++)
        {
            adj[from[e]].Add((e, to[e]));
            adj[to[e]].Add((e, from[e]));
        }

        // 3. Hierholzer je Zusammenhangskomponente, dann an virtuellen Kanten aufschneiden.
        var used = new bool[from.Count];
        var ptr = new int[n];
        var trails = new List<Trail>();
        var stack = new Stack<(int Vertex, int Edge)>();
        var circuit = new List<(int Vertex, int Edge)>();
        for (var start = 0; start < n; start++)
        {
            if (!HasUnused(start))
            {
                continue;
            }

            circuit.Clear();
            stack.Push((start, -1));
            while (stack.Count > 0)
            {
                var (v, _) = stack.Peek();
                var list = adj[v];
                while (ptr[v] < list.Count && used[list[ptr[v]].Edge])
                {
                    ptr[v]++;
                }

                if (ptr[v] < list.Count)
                {
                    var (edge, other) = list[ptr[v]];
                    used[edge] = true;
                    stack.Push((other, edge));
                }
                else
                {
                    circuit.Add(stack.Pop());
                }
            }

            Split(circuit, isVirtual, trails);
        }

        return trails;

        bool HasUnused(int v)
        {
            var list = adj[v];
            while (ptr[v] < list.Count && used[list[ptr[v]].Edge])
            {
                ptr[v]++;
            }

            return ptr[v] < list.Count;
        }
    }

    // circuit[k].Edge verbindet circuit[k].Vertex mit circuit[k+1].Vertex; der Rundweg ist geschlossen.
    private static void Split(List<(int Vertex, int Edge)> circuit, List<bool> isVirtual, List<Trail> trails)
    {
        if (circuit.Count < 2)
        {
            return;
        }

        var pieces = new List<List<int>>();
        var current = new List<int> { circuit[0].Vertex };
        var anyVirtual = false;
        for (var k = 0; k + 1 < circuit.Count; k++)
        {
            if (isVirtual[circuit[k].Edge])
            {
                anyVirtual = true;
                pieces.Add(current);
                current = [circuit[k + 1].Vertex];
            }
            else
            {
                current.Add(circuit[k + 1].Vertex);
            }
        }

        pieces.Add(current);
        if (anyVirtual && pieces.Count > 1)
        {
            // Das letzte Stück endet am Startknoten, an dem das erste beginnt → zusammenfügen.
            var last = pieces[^1];
            last.AddRange(pieces[0].Skip(1));
            pieces[0] = last;
            pieces.RemoveAt(pieces.Count - 1);
        }

        foreach (var p in pieces)
        {
            if (p.Count >= 2)
            {
                trails.Add(new Trail(p));
            }
        }
    }

    /// <summary>
    /// Ordnet die Züge so, dass die Sprünge kurz sind: nächster Nachbar ab dem Ende des vorigen Zugs,
    /// offene Züge dürfen dabei umgedreht werden. Gibt Punktlisten in Raumkoordinaten zurück.
    /// </summary>
    public static List<List<Vector3>> OrderForDrawing(WireMesh mesh, IReadOnlyList<Trail> trails)
    {
        var remaining = trails.Select(t => t.Vertices.Select(i => mesh.Vertices[i]).ToList()).ToList();
        var result = new List<List<Vector3>>(remaining.Count);
        if (remaining.Count == 0)
        {
            return result;
        }

        // Mit dem längsten Zug beginnen: wirkt ruhiger, falls nur ein Teil gezeichnet wird.
        var first = remaining.IndexOf(remaining.MaxBy(t => t.Count)!);
        var cursor = remaining[first][^1];
        result.Add(remaining[first]);
        remaining.RemoveAt(first);
        while (remaining.Count > 0)
        {
            var best = 0;
            var reverse = false;
            var bestD = float.MaxValue;
            for (var i = 0; i < remaining.Count; i++)
            {
                var t = remaining[i];
                var closed = t.Count > 2 && t[0] == t[^1];
                var ds = Vector3.DistanceSquared(cursor, t[0]);
                if (ds < bestD)
                {
                    (bestD, best, reverse) = (ds, i, false);
                }

                if (!closed)
                {
                    var de = Vector3.DistanceSquared(cursor, t[^1]);
                    if (de < bestD)
                    {
                        (bestD, best, reverse) = (de, i, true);
                    }
                }
            }

            var next = remaining[best];
            remaining.RemoveAt(best);
            if (reverse)
            {
                next.Reverse();
            }

            result.Add(next);
            cursor = next[^1];
        }

        return result;
    }
}
