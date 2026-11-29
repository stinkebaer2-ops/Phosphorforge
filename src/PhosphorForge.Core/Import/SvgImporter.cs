using System.Globalization;
using System.Numerics;
using System.Xml;
using System.Xml.Linq;
using PhosphorForge.Core.Geometry;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Core.Import;

/// <summary>Ergebnis eines SVG-Imports: Pfade (normiert auf −1 … 1, Y nach oben) und Hinweise.</summary>
public sealed record SvgImportResult(PathSet Paths, IReadOnlyList<string> Warnings);

/// <summary>
/// Schlanker SVG-Importer: path (alle Befehle inkl. Bögen), line, polyline, polygon, rect, circle, ellipse,
/// Gruppen mit transform (matrix, translate, scale, rotate, skewX, skewY) und viewBox.
/// Kurven werden adaptiv in Linien zerlegt. Unbekanntes wird übersprungen und als Hinweis gemeldet.
/// </summary>
public static class SvgImporter
{
    private static readonly HashSet<string> SkippedElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "defs", "clipPath", "mask", "symbol", "style", "title", "desc", "metadata", "pattern", "marker", "linearGradient", "radialGradient", "filter",
    };

    public static SvgImportResult Import(string svgContent)
    {
        var warnings = new List<string>();
        XDocument doc;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 50_000_000 };
            using var reader = XmlReader.Create(new StringReader(svgContent), settings);
            doc = XDocument.Load(reader);
        }
        catch (Exception ex)
        {
            return new SvgImportResult(new PathSet(), [L.F("Keine gültige SVG-Datei: {0}", ex.Message)]);
        }

        var root = doc.Root;
        if (root is null || root.Name.LocalName != "svg")
        {
            return new SvgImportResult(new PathSet(), [L.T("Die Datei enthält kein <svg>-Element.")]);
        }

        var size = DocumentSize(root);
        var tolerance = Math.Max(size * 0.0015f, 1e-4f);
        var polylines = new List<Polyline>();
        var unsupported = new HashSet<string>();
        Visit(root, Matrix3x2.Identity, polylines, tolerance, unsupported, warnings);
        foreach (var u in unsupported)
        {
            warnings.Add(L.F("<{0}> wird nicht unterstützt und wurde übersprungen.", u));
        }

        if (polylines.Count == 0)
        {
            warnings.Add(L.T("Keine zeichenbaren Pfade gefunden."));
            return new SvgImportResult(new PathSet(), warnings);
        }

        return new SvgImportResult(Normalize(polylines), warnings);
    }

    /// <summary>Zentriert und skaliert auf [−1, 1] (Seitenverhältnis bleibt), Y zeigt nach oben.</summary>
    internal static PathSet Normalize(List<Polyline> polylines)
    {
        var all = polylines.SelectMany(p => p.Points).ToList();
        var min = new Vector2(all.Min(p => p.X), all.Min(p => p.Y));
        var max = new Vector2(all.Max(p => p.X), all.Max(p => p.Y));
        var center = (min + max) / 2;
        var extent = Math.Max(max.X - min.X, max.Y - min.Y) / 2;
        var s = extent > 1e-9f ? 1f / extent : 1f;
        var m = Matrix3x2.CreateTranslation(-center) * Matrix3x2.CreateScale(s, -s);
        return new PathSet(polylines.Select(p => p.Transformed(m)));
    }

    private static float DocumentSize(XElement root)
    {
        var vb = root.Attribute("viewBox")?.Value;
        if (vb is not null)
        {
            var n = Numbers(vb);
            if (n.Count == 4)
            {
                return Math.Max(n[2], n[3]);
            }
        }

        var w = Length(root.Attribute("width")?.Value) ?? 1000;
        var h = Length(root.Attribute("height")?.Value) ?? 1000;
        return Math.Max(w, h);
    }

    private static void Visit(XElement el, Matrix3x2 parent, List<Polyline> output, float tol, HashSet<string> unsupported, List<string> warnings)
    {
        foreach (var child in el.Elements())
        {
            var name = child.Name.LocalName;
            if (SkippedElements.Contains(name) || IsHidden(child))
            {
                continue;
            }

            var m = ParseTransform(child.Attribute("transform")?.Value) * parent;
            try
            {
                switch (name)
                {
                    case "g":
                    case "a":
                    case "svg":
                    case "switch":
                        Visit(child, m, output, tol, unsupported, warnings);
                        break;
                    case "path":
                        Add(output, PathData.Parse(child.Attribute("d")?.Value ?? string.Empty, tol), m);
                        break;
                    case "line":
                        Add(output, [new Polyline([new(F(child, "x1"), F(child, "y1")), new(F(child, "x2"), F(child, "y2"))])], m);
                        break;
                    case "polyline":
                    case "polygon":
                        var nums = Numbers(child.Attribute("points")?.Value ?? string.Empty);
                        var pts = Enumerable.Range(0, nums.Count / 2).Select(i => new Vector2(nums[2 * i], nums[(2 * i) + 1])).ToList();
                        if (pts.Count > 1)
                        {
                            Add(output, [new Polyline(pts, name == "polygon")], m);
                        }

                        break;
                    case "rect":
                        var x = F(child, "x");
                        var y = F(child, "y");
                        var w = F(child, "width");
                        var h = F(child, "height");
                        if (w > 0 && h > 0)
                        {
                            Add(output, [new Polyline([new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)], closed: true)], m);
                        }

                        break;
                    case "circle":
                        Add(output, [Ellipse(F(child, "cx"), F(child, "cy"), F(child, "r"), F(child, "r"))], m);
                        break;
                    case "ellipse":
                        Add(output, [Ellipse(F(child, "cx"), F(child, "cy"), F(child, "rx"), F(child, "ry"))], m);
                        break;
                    default:
                        unsupported.Add(name);
                        break;
                }
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException)
            {
                warnings.Add(L.F("<{0}> fehlerhaft, übersprungen: {1}", name, ex.Message));
            }
        }
    }

    private static bool IsHidden(XElement el)
    {
        var display = el.Attribute("display")?.Value ?? string.Empty;
        var style = el.Attribute("style")?.Value ?? string.Empty;
        return display.Trim() == "none" || style.Replace(" ", string.Empty, StringComparison.Ordinal).Contains("display:none", StringComparison.Ordinal);
    }

    private static void Add(List<Polyline> output, IEnumerable<Polyline> paths, Matrix3x2 m)
    {
        foreach (var p in paths)
        {
            if (p.Points.Count > 1)
            {
                output.Add(p.Transformed(m));
            }
        }
    }

    private static Polyline Ellipse(float cx, float cy, float rx, float ry)
    {
        var n = 96;
        return new Polyline(Enumerable.Range(0, n).Select(i => new Vector2(cx + (rx * MathF.Cos(i * MathF.Tau / n)), cy + (ry * MathF.Sin(i * MathF.Tau / n)))), closed: true);
    }

    private static float F(XElement el, string attr) => Length(el.Attribute(attr)?.Value) ?? 0f;

    private static float? Length(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var v = value.Trim();
        var end = 0;
        while (end < v.Length && (char.IsDigit(v[end]) || v[end] is '.' or '-' or '+' or 'e' or 'E'))
        {
            end++;
        }

        return float.TryParse(v[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : null;
    }

    internal static List<float> Numbers(string s)
    {
        var tok = new PathData.Tokenizer(s);
        var list = new List<float>();
        while (tok.TryNumber(out var f))
        {
            list.Add(f);
        }

        return list;
    }

    internal static Matrix3x2 ParseTransform(string? value)
    {
        var result = Matrix3x2.Identity;
        if (string.IsNullOrWhiteSpace(value))
        {
            return result;
        }

        var i = 0;
        while (i < value.Length)
        {
            var open = value.IndexOf('(', i);
            if (open < 0)
            {
                break;
            }

            var close = value.IndexOf(')', open);
            if (close < 0)
            {
                break;
            }

            var name = value[i..open].Trim(' ', ',', '\t', '\n', '\r');
            var a = Numbers(value[(open + 1)..close]);
            Matrix3x2 m = name switch
            {
                "matrix" when a.Count == 6 => new Matrix3x2(a[0], a[1], a[2], a[3], a[4], a[5]),
                "translate" => Matrix3x2.CreateTranslation(a.ElementAtOrDefault(0), a.ElementAtOrDefault(1)),
                "scale" => Matrix3x2.CreateScale(a.ElementAtOrDefault(0), a.Count > 1 ? a[1] : a.ElementAtOrDefault(0)),
                "rotate" when a.Count >= 3 => Matrix3x2.CreateRotation(a[0] * MathF.PI / 180f, new Vector2(a[1], a[2])),
                "rotate" when a.Count >= 1 => Matrix3x2.CreateRotation(a[0] * MathF.PI / 180f),
                "skewX" when a.Count == 1 => Matrix3x2.CreateSkew(a[0] * MathF.PI / 180f, 0),
                "skewY" when a.Count == 1 => Matrix3x2.CreateSkew(0, a[0] * MathF.PI / 180f),
                _ => Matrix3x2.Identity,
            };
            // SVG: transform="A B" bedeutet A·B auf den Punkt angewandt → B zuerst.
            result = m * result;
            i = close + 1;
        }

        return result;
    }
}
