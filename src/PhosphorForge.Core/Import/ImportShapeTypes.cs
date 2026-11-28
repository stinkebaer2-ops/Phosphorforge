using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using PhosphorForge.Core.Geometry;
using PhosphorForge.Core.Shapes;

namespace PhosphorForge.Core.Import;

/// <summary>SVG-Grafik als Shape. Der SVG-Inhalt wird in der Shape gespeichert (Projekt bleibt eigenständig).</summary>
public sealed class SvgShapeType : ShapeType
{
    public const string SvgKey = "svg";
    public const string SourceNameKey = "source";

    // Parse-Ergebnis je SVG-Text zwischenspeichern: Reglerbewegungen sollen nicht jedes Mal neu parsen.
    private static readonly ConditionalWeakTable<string, SvgImportResult> Cache = new();

    public override string Id => "svg";

    public override string DisplayName => "SVG-Grafik";

    public override string Category => "Text & Import";

    public override IReadOnlyList<ParamDescriptor> Params { get; } = [new("size", "Größe", 0, 1.5, 0.9)];

    public override IReadOnlyList<TextParamDescriptor> TextParams { get; } =
    [
        new(SvgKey, "SVG-Inhalt", DefaultSvg, TextParamKind.Data),
        new(SourceNameKey, "Quelle", "Beispiel", TextParamKind.Data),
    ];

    /// <summary>Kleines eingebautes Beispiel (Blitz), damit eine neue SVG-Shape sofort etwas zeigt.</summary>
    public const string DefaultSvg = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 100'><path d='M55 5 L20 55 H48 L40 95 L80 40 H52 Z'/></svg>";

    public static SvgImportResult Parse(string svg) => Cache.GetValue(svg, SvgImporter.Import);

    public override PathSet Build(ShapeDefinition s)
    {
        var result = Parse(s.GetText(SvgKey));
        return result.Paths.Transformed(Matrix3x2.CreateScale(s.GetF("size")));
    }
}

/// <summary>Mit der Maus gezeichnete Shape. Punkte werden als Text gespeichert: Striche mit „|“ getrennt.</summary>
public sealed class FreehandShapeType : ShapeType
{
    public const string PointsKey = "points";

    public override string Id => "freehand";

    public override string DisplayName => "Freihand";

    public override string Category => "Text & Import";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("smoothing", "Glättung", 0, 5, 2, IsInteger: true),
        ParamDescriptor.Choice("closed", "Striche schließen", ["Nein", "Ja"], 0),
    ];

    public override IReadOnlyList<TextParamDescriptor> TextParams { get; } =
        [new(PointsKey, "Punkte", "-0.5,0 0,0.5 0.5,0", TextParamKind.Data)];

    public override PathSet Build(ShapeDefinition s)
    {
        var closed = s.GetI("closed") == 1;
        var smoothing = s.GetI("smoothing");
        var set = new PathSet();
        foreach (var stroke in ParseStrokes(s.GetText(PointsKey)))
        {
            var pts = Curves.Simplify(stroke, 0.002f);
            if (pts.Count < 2)
            {
                continue;
            }

            set.Paths.Add(new Polyline(Curves.Chaikin(pts, smoothing, closed && pts.Count > 2), closed));
        }

        return set;
    }

    /// <summary>Wandelt Striche in das Speicherformat um.</summary>
    public static string Serialize(IEnumerable<IReadOnlyList<Vector2>> strokes)
    {
        var sb = new StringBuilder();
        foreach (var stroke in strokes)
        {
            if (sb.Length > 0)
            {
                sb.Append('|');
            }

            sb.AppendJoin(' ', stroke.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.X:0.####},{p.Y:0.####}")));
        }

        return sb.ToString();
    }

    public static List<List<Vector2>> ParseStrokes(string text)
    {
        var strokes = new List<List<Vector2>>();
        foreach (var part in text.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var pts = new List<Vector2>();
            foreach (var pair in part.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var xy = pair.Split(',');
                if (xy.Length == 2
                    && float.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                    && float.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
                    && float.IsFinite(x) && float.IsFinite(y))
                {
                    pts.Add(new Vector2(x, y));
                }
            }

            if (pts.Count > 0)
            {
                strokes.Add(pts);
            }
        }

        return strokes;
    }
}
