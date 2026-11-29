using System.Globalization;
using System.Numerics;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Core.Import;

/// <summary>Rohdaten einer OBJ-Datei: Eckpunkte, Flächen (Vielecke) und Linien.</summary>
public sealed record ObjData(
    IReadOnlyList<Vector3> Vertices,
    IReadOnlyList<int[]> Faces,
    IReadOnlyList<int[]> Lines,
    IReadOnlyList<string> Warnings)
{
    public bool IsEmpty => Faces.Count == 0 && Lines.Count == 0;
}

/// <summary>
/// Liest Wavefront-OBJ (Text). Unterstützt: <c>v</c>, <c>f</c> (auch v/vt/vn, negative Indizes),
/// <c>l</c>. Alles andere (Texturen, Normalen, Materialien, Gruppen) wird ignoriert, weil nur
/// Kanten gezeichnet werden. Fehlerhafte Zeilen werden übersprungen und gezählt – nie Absturz.
/// </summary>
public static class ObjImporter
{
    public const int MaxVertices = 500_000;

    public static ObjData Parse(string text)
    {
        var vertices = new List<Vector3>();
        var faces = new List<int[]>();
        var lines = new List<int[]>();
        var warnings = new List<string>();
        var badLines = 0;
        var badIndices = 0;
        foreach (var raw in (text ?? string.Empty).Split('\n'))
        {
            var line = raw.Trim();
            var hash = line.IndexOf('#', StringComparison.Ordinal);
            if (hash >= 0)
            {
                line = line[..hash].TrimEnd();
            }

            if (line.Length < 2)
            {
                continue;
            }

            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            switch (parts[0])
            {
                case "v":
                    if (vertices.Count >= MaxVertices)
                    {
                        warnings.Add(L.F("Mehr als {0:N0} Eckpunkte – der Rest wurde ignoriert.", MaxVertices));
                        return Result();
                    }

                    if (parts.Length >= 4 && TryFloat(parts[1], out var x) && TryFloat(parts[2], out var y) && TryFloat(parts[3], out var z))
                    {
                        vertices.Add(new Vector3(x, y, z));
                    }
                    else
                    {
                        badLines++;
                        vertices.Add(Vector3.Zero); // Platzhalter, damit spätere Indizes stimmen
                    }

                    break;

                case "f":
                case "l":
                    var idx = new List<int>(parts.Length - 1);
                    var ok = true;
                    for (var i = 1; i < parts.Length; i++)
                    {
                        var token = parts[i];
                        var slash = token.IndexOf('/', StringComparison.Ordinal);
                        if (slash >= 0)
                        {
                            token = token[..slash];
                        }

                        if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var k) || k == 0)
                        {
                            ok = false;
                            break;
                        }

                        // OBJ zählt ab 1; negative Werte zählen vom Ende der bisherigen Liste.
                        var resolved = k > 0 ? k - 1 : vertices.Count + k;
                        if (resolved < 0 || resolved >= vertices.Count)
                        {
                            ok = false;
                            break;
                        }

                        idx.Add(resolved);
                    }

                    if (!ok || idx.Count < 2)
                    {
                        badIndices++;
                        break;
                    }

                    (parts[0] == "f" ? faces : lines).Add([.. idx]);
                    break;
            }
        }

        return Result();

        ObjData Result()
        {
            if (badLines > 0)
            {
                warnings.Add(L.F("{0} Eckpunkt-Zeile(n) unlesbar.", badLines));
            }

            if (badIndices > 0)
            {
                warnings.Add(L.F("{0} Fläche(n)/Linie(n) mit ungültigen Indizes übersprungen.", badIndices));
            }

            if (faces.Count == 0 && lines.Count == 0)
            {
                warnings.Add(L.T("Keine Flächen oder Linien gefunden."));
            }

            return new ObjData(vertices, faces, lines, warnings);
        }
    }

    private static bool TryFloat(string s, out float v) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && float.IsFinite(v);
}
