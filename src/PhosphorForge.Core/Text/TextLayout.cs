using System.Numerics;
using PhosphorForge.Core.Geometry;

namespace PhosphorForge.Core.Text;

public enum TextAlign
{
    Left = 0,
    Center = 1,
    Right = 2,
}

/// <summary>Ein gesetztes Zeichen: Strahlzüge in Layout-Einheiten (Versalhöhe = 1) und seine horizontale Lage.</summary>
public sealed record PlacedGlyph(char Character, float Left, float Right, IReadOnlyList<Polyline> Strokes);

/// <summary>Setzt Text mit dem Strichfont: Zeilen, Ausrichtung, Laufweite. Einheiten: Versalhöhe = 1.</summary>
public static class TextLayout
{
    /// <summary>Text in Zeilen ("\n" oder die Zeichenfolge "\n" im Eingabefeld) setzen; Ergebnis um (0,0) zentriert.</summary>
    public static List<PlacedGlyph> Layout(string text, StrokeFont font, TextAlign align, float letterSpacing = 0f, float lineSpacing = 1.6f)
    {
        var lines = (text ?? string.Empty).Replace("\\n", "\n", StringComparison.Ordinal).Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');
        var scale = 1f / StrokeFont.CapHeight;
        var gap = (StrokeFont.LetterGap + (letterSpacing * StrokeFont.CapHeight)) * scale;
        var result = new List<PlacedGlyph>();
        var lineWidths = lines.Select(l => LineWidth(l, font, scale, gap)).ToArray();
        var maxWidth = lineWidths.Length == 0 ? 0 : lineWidths.Max();
        var totalHeight = ((lines.Length - 1) * lineSpacing) + 1f;

        for (var li = 0; li < lines.Length; li++)
        {
            var width = lineWidths[li];
            var x = align switch
            {
                TextAlign.Left => -maxWidth / 2,
                TextAlign.Right => (maxWidth / 2) - width,
                _ => -width / 2,
            };
            var baseline = (totalHeight / 2) - 1f - (li * lineSpacing);
            foreach (var c in lines[li])
            {
                var g = font.Get(c);
                var m = Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(x, baseline);
                var strokes = g.Strokes.Select(s => s.Transformed(m)).ToList();
                var adv = g.Advance * scale;
                result.Add(new PlacedGlyph(c, x, x + adv, strokes));
                x += adv + gap;
            }
        }

        return result;
    }

    private static float LineWidth(string line, StrokeFont font, float scale, float gap)
    {
        if (line.Length == 0)
        {
            return 0;
        }

        var w = line.Sum(c => font.Get(c).Advance * scale);
        return w + (gap * (line.Length - 1));
    }
}
