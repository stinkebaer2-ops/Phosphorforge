using System.Numerics;

namespace PhosphorForge.Core.Meshes;

/// <summary>Eine Kante zwischen zwei Eckpunkten (A &lt; B nach <see cref="Normalized"/>).</summary>
public readonly record struct MeshEdge(int A, int B)
{
    public MeshEdge Normalized() => A <= B ? this : new MeshEdge(B, A);
}

/// <summary>
/// Drahtgitter: Eckpunkte + Kanten. Flächen werden nur zum Bestimmen der sichtbaren Kanten gebraucht
/// (siehe <see cref="MeshEdges"/>); gezeichnet werden ausschließlich Kanten.
/// </summary>
public sealed class WireMesh
{
    public WireMesh(IReadOnlyList<Vector3> vertices, IReadOnlyList<MeshEdge> edges)
    {
        Vertices = vertices;
        Edges = edges;
    }

    public IReadOnlyList<Vector3> Vertices { get; }

    public IReadOnlyList<MeshEdge> Edges { get; }

    /// <summary>
    /// Verschiebt den Mittelpunkt der Bounding-Box in den Ursprung und skaliert so, dass der am
    /// weitesten entfernte benutzte Punkt Abstand 1 hat. Nicht benutzte Punkte zählen nicht mit.
    /// </summary>
    public WireMesh Normalized()
    {
        if (Edges.Count == 0)
        {
            return this;
        }

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var e in Edges)
        {
            min = Vector3.Min(min, Vector3.Min(Vertices[e.A], Vertices[e.B]));
            max = Vector3.Max(max, Vector3.Max(Vertices[e.A], Vertices[e.B]));
        }

        var center = (min + max) * 0.5f;
        var radius = 0f;
        foreach (var e in Edges)
        {
            radius = MathF.Max(radius, MathF.Max((Vertices[e.A] - center).Length(), (Vertices[e.B] - center).Length()));
        }

        var scale = radius > 1e-9f ? 1f / radius : 1f;
        var v = new Vector3[Vertices.Count];
        for (var i = 0; i < v.Length; i++)
        {
            v[i] = (Vertices[i] - center) * scale;
        }

        return new WireMesh(v, Edges);
    }
}

/// <summary>Kanten aus Flächen und Linien gewinnen: Duplikate entfernen, optional nur „Merkmalskanten“.</summary>
public static class MeshEdges
{
    /// <summary>
    /// Erzeugt die Kantenliste. Jede Kante kommt genau einmal vor. Ist <paramref name="featureAngleDegrees"/>
    /// größer 0, entfallen Kanten zwischen genau zwei Flächen, deren Normalen weniger als diesen Winkel
    /// auseinanderliegen (z. B. die Diagonalen triangulierter Vierecke). Linien (<paramref name="lines"/>)
    /// bleiben immer erhalten.
    /// </summary>
    public static List<MeshEdge> Build(
        IReadOnlyList<Vector3> vertices,
        IEnumerable<IReadOnlyList<int>> faces,
        IEnumerable<IReadOnlyList<int>>? lines,
        float featureAngleDegrees)
    {
        var normals = new Dictionary<MeshEdge, List<Vector3>>();
        var order = new List<MeshEdge>();
        foreach (var f in faces)
        {
            if (f.Count < 2)
            {
                continue;
            }

            var n = FaceNormal(vertices, f);
            for (var i = 0; i < f.Count; i++)
            {
                var e = new MeshEdge(f[i], f[(i + 1) % f.Count]).Normalized();
                if (e.A == e.B || (f.Count == 2 && i == 1))
                {
                    continue;
                }

                if (!normals.TryGetValue(e, out var list))
                {
                    list = [];
                    normals[e] = list;
                    order.Add(e);
                }

                list.Add(n);
            }
        }

        var cosLimit = MathF.Cos(Math.Clamp(featureAngleDegrees, 0, 180) * MathF.PI / 180f);
        var result = new List<MeshEdge>(order.Count);
        var seen = new HashSet<MeshEdge>();
        foreach (var e in order)
        {
            var ns = normals[e];
            if (featureAngleDegrees > 0 && ns.Count == 2 && ns[0] != Vector3.Zero && ns[1] != Vector3.Zero
                && MathF.Abs(Vector3.Dot(ns[0], ns[1])) >= cosLimit)
            {
                // Beide Flächen liegen (fast) in einer Ebene → Kante ist eine unsichtbare Hilfskante.
                // Abs(): Flächen mit uneinheitlicher Orientierung zählen ebenfalls als eben.
                continue;
            }

            if (seen.Add(e))
            {
                result.Add(e);
            }
        }

        if (lines is not null)
        {
            foreach (var l in lines)
            {
                for (var i = 0; i + 1 < l.Count; i++)
                {
                    var e = new MeshEdge(l[i], l[i + 1]).Normalized();
                    if (e.A != e.B && seen.Add(e))
                    {
                        result.Add(e);
                    }
                }
            }
        }

        return result;
    }

    /// <summary>Normale nach Newell (robust auch für nicht ganz ebene Vielecke); Null-Vektor bei Entartung.</summary>
    public static Vector3 FaceNormal(IReadOnlyList<Vector3> v, IReadOnlyList<int> f)
    {
        var n = Vector3.Zero;
        for (var i = 0; i < f.Count; i++)
        {
            var a = v[f[i]];
            var b = v[f[(i + 1) % f.Count]];
            n.X += (a.Y - b.Y) * (a.Z + b.Z);
            n.Y += (a.Z - b.Z) * (a.X + b.X);
            n.Z += (a.X - b.X) * (a.Y + b.Y);
        }

        var len = n.Length();
        return len > 1e-12f ? n / len : Vector3.Zero;
    }
}
