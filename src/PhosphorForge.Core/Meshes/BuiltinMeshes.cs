using System.Numerics;

namespace PhosphorForge.Core.Meshes;

/// <summary>Die eingebauten 3D-Körper. Alle normalisiert (Mittelpunkt 0, Radius 1).</summary>
public static class BuiltinMeshes
{
    private static readonly float Phi = (1f + MathF.Sqrt(5f)) / 2f;

    public static IReadOnlyList<string> Names { get; } =
        ["Würfel", "Tetraeder", "Oktaeder", "Dodekaeder", "Ikosaeder", "Kugel", "Torus", "Zylinder"];

    private static readonly Lazy<WireMesh>[] Cache =
    [
        new(() => FromNearestPairs(Cube())),
        new(() => FromNearestPairs([new(1, 1, 1), new(1, -1, -1), new(-1, 1, -1), new(-1, -1, 1)])),
        new(() => FromNearestPairs([new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1)])),
        new(() => FromNearestPairs(Dodecahedron())),
        new(() => FromNearestPairs(Icosahedron())),
        new(() => Sphere(8, 12)),
        new(() => Torus(0.65f, 0.3f, 16, 8)),
        new(() => Cylinder(16)),
    ];

    public static WireMesh Get(int index) => Cache[Math.Clamp(index, 0, Cache.Length - 1)].Value;

    /// <summary>
    /// Für platonische Körper: Kanten sind genau die Punktpaare mit dem kleinsten Abstand.
    /// </summary>
    private static WireMesh FromNearestPairs(Vector3[] v)
    {
        var min = float.MaxValue;
        for (var i = 0; i < v.Length; i++)
        {
            for (var j = i + 1; j < v.Length; j++)
            {
                min = MathF.Min(min, Vector3.Distance(v[i], v[j]));
            }
        }

        var edges = new List<MeshEdge>();
        for (var i = 0; i < v.Length; i++)
        {
            for (var j = i + 1; j < v.Length; j++)
            {
                if (Vector3.Distance(v[i], v[j]) < min * 1.001f)
                {
                    edges.Add(new MeshEdge(i, j));
                }
            }
        }

        return new WireMesh(v, edges).Normalized();
    }

    private static Vector3[] Cube()
    {
        var v = new List<Vector3>();
        foreach (var x in new[] { -1f, 1f })
        {
            foreach (var y in new[] { -1f, 1f })
            {
                foreach (var z in new[] { -1f, 1f })
                {
                    v.Add(new Vector3(x, y, z));
                }
            }
        }

        return [.. v];
    }

    private static Vector3[] Dodecahedron()
    {
        var v = new List<Vector3>(Cube());
        var a = 1f / Phi;
        foreach (var s1 in new[] { -1f, 1f })
        {
            foreach (var s2 in new[] { -1f, 1f })
            {
                v.Add(new Vector3(0, s1 * a, s2 * Phi));
                v.Add(new Vector3(s1 * a, s2 * Phi, 0));
                v.Add(new Vector3(s1 * Phi, 0, s2 * a));
            }
        }

        return [.. v];
    }

    private static Vector3[] Icosahedron()
    {
        var v = new List<Vector3>();
        foreach (var s1 in new[] { -1f, 1f })
        {
            foreach (var s2 in new[] { -1f, 1f })
            {
                v.Add(new Vector3(0, s1, s2 * Phi));
                v.Add(new Vector3(s1, s2 * Phi, 0));
                v.Add(new Vector3(s2 * Phi, 0, s1));
            }
        }

        return [.. v];
    }

    /// <summary>Breiten- und Längenkreise; Pole als einzelne Punkte.</summary>
    private static WireMesh Sphere(int rings, int segments)
    {
        var v = new List<Vector3> { new(0, 1, 0), new(0, -1, 0) };
        var edges = new List<MeshEdge>();
        int Index(int ring, int seg) => 2 + ((ring - 1) * segments) + (seg % segments);
        for (var r = 1; r < rings; r++)
        {
            var theta = MathF.PI * r / rings;
            for (var s = 0; s < segments; s++)
            {
                var p = MathF.Tau * s / segments;
                v.Add(new Vector3(MathF.Sin(theta) * MathF.Cos(p), MathF.Cos(theta), MathF.Sin(theta) * MathF.Sin(p)));
            }
        }

        for (var r = 1; r < rings; r++)
        {
            for (var s = 0; s < segments; s++)
            {
                edges.Add(new MeshEdge(Index(r, s), Index(r, s + 1)));                        // Breitenkreis
                edges.Add(r == 1 ? new MeshEdge(0, Index(r, s)) : new MeshEdge(Index(r - 1, s), Index(r, s))); // Längenkreis
            }
        }

        for (var s = 0; s < segments; s++)
        {
            edges.Add(new MeshEdge(Index(rings - 1, s), 1));
        }

        return new WireMesh(v, edges).Normalized();
    }

    private static WireMesh Torus(float major, float minor, int segments, int sides)
    {
        var v = new List<Vector3>();
        var edges = new List<MeshEdge>();
        int Index(int seg, int side) => ((seg % segments) * sides) + (side % sides);
        for (var i = 0; i < segments; i++)
        {
            var u = MathF.Tau * i / segments;
            for (var j = 0; j < sides; j++)
            {
                var w = MathF.Tau * j / sides;
                var r = major + (minor * MathF.Cos(w));
                v.Add(new Vector3(r * MathF.Cos(u), minor * MathF.Sin(w), r * MathF.Sin(u)));
            }
        }

        for (var i = 0; i < segments; i++)
        {
            for (var j = 0; j < sides; j++)
            {
                edges.Add(new MeshEdge(Index(i, j), Index(i, j + 1)));
                edges.Add(new MeshEdge(Index(i, j), Index(i + 1, j)));
            }
        }

        return new WireMesh(v, edges).Normalized();
    }

    private static WireMesh Cylinder(int segments)
    {
        var v = new List<Vector3>();
        var edges = new List<MeshEdge>();
        for (var i = 0; i < segments; i++)
        {
            var a = MathF.Tau * i / segments;
            v.Add(new Vector3(MathF.Cos(a) * 0.7f, 1, MathF.Sin(a) * 0.7f));
            v.Add(new Vector3(MathF.Cos(a) * 0.7f, -1, MathF.Sin(a) * 0.7f));
        }

        for (var i = 0; i < segments; i++)
        {
            var n = (i + 1) % segments;
            edges.Add(new MeshEdge(2 * i, 2 * n));
            edges.Add(new MeshEdge((2 * i) + 1, (2 * n) + 1));
            if (i % 2 == 0)
            {
                edges.Add(new MeshEdge(2 * i, (2 * i) + 1)); // jede zweite Mantellinie: luftiger
            }
        }

        return new WireMesh(v, edges).Normalized();
    }
}
