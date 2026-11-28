using System.Numerics;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Geometry;
using PhosphorForge.Core.Shapes;

namespace PhosphorForge.Core.Text;

/// <summary>Text-Shape mit dem eingebauten Strichfont; optional als Laufschrift.</summary>
public sealed class TextShapeType : ShapeType
{
    public const string TextKey = "text";

    public override string Id => "text";

    public override string DisplayName => "Text";

    public override string Category => "Text & Import";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("size", "Schriftgröße", 0.05, 1.5, 0.35),
        ParamDescriptor.Choice("align", "Ausrichtung", ["Links", "Mitte", "Rechts"], 1),
        new("letterSpacing", "Laufweite", -0.15, 1, 0),
        new("lineSpacing", "Zeilenabstand", 1, 3, 1.6),
        ParamDescriptor.Choice("marquee", "Laufschrift", ["Aus", "An"], 0, "Laufschrift"),
        new("marqueeSpeed", "Tempo", -6, 6, 1.5, Unit: " Zeichen/s", Group: "Laufschrift"),
        new("marqueeWidth", "Fensterbreite", 0.2, 2.5, 1.8, Group: "Laufschrift"),
    ];

    public override IReadOnlyList<TextParamDescriptor> TextParams { get; } =
        [new(TextKey, "Text (\\n = neue Zeile)", "PHOSPHOR", TextParamKind.Text)];

    public override PathSet Build(ShapeDefinition s)
    {
        var size = s.GetF("size");
        var glyphs = TextLayout.Layout(s.GetText(TextKey), StrokeFont.Default, (TextAlign)s.GetI("align"), s.GetF("letterSpacing"), s.GetF("lineSpacing"));
        var m = Matrix3x2.CreateScale(size);
        return new PathSet(glyphs.SelectMany(g => g.Strokes).Select(p => p.Transformed(m)));
    }

    public override ScenePart? CreateLivePart(ShapeDefinition s, TimelineOptions timeline, Matrix3x2 transform)
    {
        if (s.GetI("marquee") == 0)
        {
            return null;
        }

        var text = s.GetText(TextKey).Replace("\\n", " ", StringComparison.Ordinal).Replace('\n', ' ');
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return MarqueePart.Create(text, s.GetF("size"), s.GetF("letterSpacing"), s.GetF("marqueeSpeed"), s.GetF("marqueeWidth"), timeline, transform);
    }
}

/// <summary>
/// Laufschrift: Der Text liegt als lange, zeitlich gleichmäßig abgetastete Spur vor. Pro Sample wird nur
/// der Zeitabschnitt der gerade im Fenster sichtbaren Zeichen gezeichnet und um den Scroll-Versatz verschoben.
/// </summary>
public sealed class MarqueePart : ScenePart
{
    private const int LutSize = 1 << 15;

    private readonly Vector2[] _lut;
    private readonly float[] _left;    // linke Kante je Zeichen (Spur-Koordinaten)
    private readonly float[] _right;
    private readonly double[] _t0;     // Zeitanteil, an dem das Zeichen beginnt (0..1)
    private readonly double[] _t1;     // Zeitanteil, an dem das Zeichen fertig gezeichnet ist
    private readonly double _period;   // Breite Text + Abstand
    private readonly double _speed;    // Spur-Einheiten pro Sekunde
    private readonly double _window;
    private readonly Matrix3x2 _m;

    private MarqueePart(Vector2[] lut, float[] left, float[] right, double[] t0, double[] t1, double period, double speed, double window, Matrix3x2 m)
    {
        _lut = lut;
        _left = left;
        _right = right;
        _t0 = t0;
        _t1 = t1;
        _period = period;
        _speed = speed;
        _window = window;
        _m = m;
    }

    internal static MarqueePart? Create(string text, float size, float letterSpacing, float charsPerSecond, float windowWidth, TimelineOptions timeline, Matrix3x2 transform)
    {
        var font = StrokeFont.Default;
        // Ein Durchlauf: Text + Abstand (Fensterbreite), so oft wiederholt, dass das Fenster immer gefüllt ist.
        var single = TextLayout.Layout(text, font, TextAlign.Left, letterSpacing);
        var textWidth = single.Count == 0 ? 0 : single[^1].Right - single[0].Left;
        var window = windowWidth / Math.Max(size, 1e-3f);           // Fenster in Layout-Einheiten (Versalhöhe = 1)
        var period = textWidth + window;
        var copies = Math.Max(2, (int)Math.Ceiling(window / period) + 2);
        var glyphs = new List<PlacedGlyph>();
        for (var c = 0; c < copies; c++)
        {
            var dx = (c * period) - single[0].Left;
            glyphs.AddRange(single.Select(g => new PlacedGlyph(g.Character, g.Left + dx, g.Right + dx,
                g.Strokes.Select(s => s.Transformed(Matrix3x2.CreateTranslation(dx, 0))).ToList())));
        }

        var drawn = glyphs.Where(g => g.Strokes.Count > 0).ToList();
        if (drawn.Count == 0)
        {
            return null;
        }

        // Zeitachse in Zeichenreihenfolge: je Zeichen eigene Segmente (inkl. Sprung zum nächsten Zeichen),
        // dabei Beginn und Ende der Zeichenzeit merken.
        var segments = new List<PathTimeline.TimedSegment>();
        var starts = new List<double>();
        var ends = new List<double>();
        double acc = 0;
        var blanking = Math.Max(1f, timeline.BlankingSpeed);
        for (var gi = 0; gi < drawn.Count; gi++)
        {
            var strokes = drawn[gi].Strokes;
            var next = drawn[(gi + 1) % drawn.Count].Strokes[0].Start;
            var glyphSegments = PathTimeline.BuildSegments(strokes, timeline, next);
            var finalJump = Vector2.Distance(strokes[^1].End, next) / blanking;
            starts.Add(acc);
            var glyphTime = glyphSegments.Sum(s => s.Duration);
            ends.Add(acc + glyphTime - finalJump);
            acc += glyphTime;
            segments.AddRange(glyphSegments);
        }

        var t0 = starts.Select(v => v / acc).ToArray();
        var t1 = ends.Select(v => v / acc).ToArray();
        var lut = PathTimeline.SampleSegments(segments, LutSize);
        var m = Matrix3x2.CreateScale(size) * transform;
        var avgAdvance = textWidth / Math.Max(1, text.Length);
        return new MarqueePart(lut, [.. drawn.Select(g => g.Left)], [.. drawn.Select(g => g.Right)], t0, t1, period, charsPerSecond * avgAdvance, window, m);
    }

    public override void Sample(double u, ref readonly SampleContext context, out float x, out float y)
    {
        // Scroll-Versatz innerhalb einer Periode; negatives Tempo läuft rückwärts.
        var shift = context.Time * _speed / _period;
        var offset = (shift - Math.Floor(shift)) * _period;
        var wl = offset;
        var wr = offset + _window;

        var first = FirstRightOf(wl);
        var last = LastLeftOf(wr);
        if (last < first)
        {
            x = 0;
            y = 0;
            return;
        }

        var t = _t0[first] + ((_t1[last] - _t0[first]) * u);
        var f = t * _lut.Length;
        var i = (int)f;
        if (i >= _lut.Length - 1)
        {
            i = _lut.Length - 2;
        }

        var frac = (float)(f - i);
        var a = _lut[i];
        var b = _lut[i + 1];
        var px = a.X + ((b.X - a.X) * frac) - (float)(offset + (_window * 0.5));
        var py = a.Y + ((b.Y - a.Y) * frac) - 0.5f; // vertikal um die Versalhöhe zentrieren
        x = (px * _m.M11) + (py * _m.M21) + _m.M31;
        y = (px * _m.M12) + (py * _m.M22) + _m.M32;
    }

    private int FirstRightOf(double v)
    {
        int lo = 0, hi = _right.Length - 1, ans = _right.Length;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            if (_right[mid] > v)
            {
                ans = mid;
                hi = mid - 1;
            }
            else
            {
                lo = mid + 1;
            }
        }

        return ans;
    }

    private int LastLeftOf(double v)
    {
        int lo = 0, hi = _left.Length - 1, ans = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            if (_left[mid] < v)
            {
                ans = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return ans;
    }
}
