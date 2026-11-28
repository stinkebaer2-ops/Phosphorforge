using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using PhosphorForge.Core.Geometry;

namespace PhosphorForge.Core.Text;

/// <summary>Ein Zeichen des Strichfonts: Strahlzüge in Font-Einheiten und Vorschub.</summary>
public sealed record StrokeGlyph(char Character, float Advance, IReadOnlyList<Polyline> Strokes);

/// <summary>
/// Single-Stroke-Vektorfont (jede Linie wird genau einmal gezogen, ideal für Oszilloskope).
/// Lädt das eigene Textformat (.pffont, siehe Kopf der Datei PhosphorStroke.pffont).
/// </summary>
public sealed partial class StrokeFont
{
    public const float CapHeight = 6f;
    public const float LetterGap = 1.2f;

    private static readonly Lazy<StrokeFont> DefaultFont = new(LoadEmbedded);
    private readonly Dictionary<char, StrokeGlyph> _glyphs;

    private StrokeFont(Dictionary<char, StrokeGlyph> glyphs) => _glyphs = glyphs;

    /// <summary>Der eingebaute Font „PhosphorStroke“.</summary>
    public static StrokeFont Default => DefaultFont.Value;

    public IReadOnlyCollection<char> Characters => _glyphs.Keys;

    /// <summary>Glyph für ein Zeichen; unbekannte Zeichen werden als „?“ dargestellt.</summary>
    public StrokeGlyph Get(char c)
    {
        if (_glyphs.TryGetValue(c, out var g))
        {
            return g;
        }

        // Fehlende Kleinbuchstaben/Sonderformen auf naheliegende Glyphen abbilden.
        var upper = char.ToUpperInvariant(c);
        if (_glyphs.TryGetValue(upper, out g))
        {
            return g;
        }

        return c == '\t' ? _glyphs[' '] : _glyphs['?'];
    }

    public bool Contains(char c) => _glyphs.ContainsKey(c);

    public static StrokeFont Parse(string source)
    {
        var glyphs = new Dictionary<char, StrokeGlyph>();
        var lineNo = 0;
        foreach (var raw in source.Split('\n'))
        {
            lineNo++;
            var line = raw.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var m = GlyphLine().Match(line);
            if (!m.Success)
            {
                if (line.StartsWith('#'))
                {
                    continue;
                }

                throw new FormatException($"Font-Zeile {lineNo} ist ungültig: {line}");
            }

            var name = m.Groups["c"].Value;
            var c = name == "space" ? ' ' : (name.Length == 1 ? name[0] : throw new FormatException($"Font-Zeile {lineNo}: Zeichen „{name}“ ungültig."));
            var advance = float.Parse(m.Groups["w"].Value, CultureInfo.InvariantCulture);
            glyphs[c] = new StrokeGlyph(c, advance, ParseStrokes(m.Groups["cmd"].Value, lineNo));
        }

        if (!glyphs.ContainsKey(' ') || !glyphs.ContainsKey('?'))
        {
            throw new FormatException("Font braucht mindestens Leerzeichen und „?“.");
        }

        return new StrokeFont(glyphs);
    }

    private static StrokeFont LoadEmbedded()
    {
        using var stream = typeof(StrokeFont).Assembly.GetManifestResourceStream("PhosphorForge.Fonts.PhosphorStroke.pffont")
            ?? throw new InvalidOperationException("Eingebetteter Font fehlt.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    private static List<Polyline> ParseStrokes(string commands, int lineNo)
    {
        var strokes = new List<Polyline>();
        var current = new List<Vector2>();

        void Flush()
        {
            if (current.Count > 1)
            {
                strokes.Add(new Polyline(current));
            }

            current = [];
        }

        foreach (var token in commands.Split([' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var op = token[0];
            var nums = token[1..].Split(',').Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            switch (op)
            {
                case 'M' when nums.Length == 2:
                    Flush();
                    current.Add(new Vector2(nums[0], nums[1]));
                    break;
                case 'L' when nums.Length == 2:
                    current.Add(new Vector2(nums[0], nums[1]));
                    break;
                case 'A' when nums.Length == 6:
                    AppendArc(current, nums[0], nums[1], nums[2], nums[3], nums[4], nums[5]);
                    break;
                default:
                    throw new FormatException($"Font-Zeile {lineNo}: Befehl „{token}“ ungültig.");
            }
        }

        Flush();
        return strokes;
    }

    private static void AppendArc(List<Vector2> pts, float cx, float cy, float rx, float ry, float a0, float a1)
    {
        var sweep = a1 - a0;
        var steps = Math.Max(4, (int)MathF.Ceiling(MathF.Abs(sweep) / 7.5f));
        for (var i = 0; i <= steps; i++)
        {
            var a = (a0 + (sweep * i / steps)) * MathF.PI / 180f;
            var p = new Vector2(cx + (rx * MathF.Cos(a)), cy + (ry * MathF.Sin(a)));
            // Bogen setzt direkt am vorherigen Punkt an: doppelten Punkt vermeiden.
            if (i == 0 && pts.Count > 0 && Vector2.Distance(pts[^1], p) < 0.05f)
            {
                continue;
            }

            pts.Add(p);
        }
    }

    [GeneratedRegex(@"^(?<c>\S+) (?<w>[0-9]+(?:\.[0-9]+)?):(?<cmd>.*)$")]
    private static partial Regex GlyphLine();
}
