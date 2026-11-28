using PhosphorForge.Core.Engine;
using SkiaSharp;

namespace PhosphorForge.Rendering;

/// <summary>
/// Einfacher XY-Scope: zeichnet die jüngsten Samples als leuchtende Linie (additiv, mit leichtem Glow).
/// Wird in M3 durch die volle Phosphor-Simulation ergänzt; bleibt als schneller Fallback erhalten.
/// </summary>
public sealed class SimpleScopeRenderer : IDisposable
{
    private readonly SKPaint _gridPaint = new() { Color = new SKColor(255, 255, 255, 22), StrokeWidth = 1, IsAntialias = false };
    private readonly SKPaint _glowPaint = new() { Style = SKPaintStyle.Stroke, IsAntialias = true, BlendMode = SKBlendMode.Plus, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
    private readonly SKPaint _beamPaint = new() { Style = SKPaintStyle.Stroke, IsAntialias = true, BlendMode = SKBlendMode.Plus, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
    private readonly SKPath _path = new();
    private SKMaskFilter? _glowFilter;
    private float _glowSigma = -1;

    public PhosphorLook Look { get; set; } = PhosphorLook.ClassicGreen;

    public bool ShowGrid { get; set; } = true;

    /// <summary>Strahlbreite in Pixeln.</summary>
    public float BeamWidth { get; set; } = 1.6f;

    /// <summary>Zoom (1 = ±1 füllt die kürzere Seite).</summary>
    public float Zoom { get; set; } = 1f;

    public void Render(SKCanvas canvas, int width, int height, ReadOnlySpan<ScopeSample> samples)
    {
        canvas.Clear(SKColors.Black);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var size = Math.Min(width, height) * 0.5f * 0.92f * Zoom;
        var cx = width * 0.5f;
        var cy = height * 0.5f;

        if (ShowGrid)
        {
            DrawGrid(canvas, cx, cy, size);
        }

        if (samples.Length < 2)
        {
            return;
        }

        _path.Reset();
        _path.MoveTo(cx + (samples[0].X * size), cy - (samples[0].Y * size));
        for (var i = 1; i < samples.Length; i++)
        {
            _path.LineTo(cx + (samples[i].X * size), cy - (samples[i].Y * size));
        }

        var beam = ToSkColor(Look.Beam);
        var sigma = Math.Max(2f, BeamWidth * 3f);
        if (Math.Abs(sigma - _glowSigma) > 0.01f)
        {
            _glowFilter?.Dispose();
            _glowFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma);
            _glowSigma = sigma;
        }

        _glowPaint.Color = beam.WithAlpha(70);
        _glowPaint.StrokeWidth = BeamWidth * 3f;
        _glowPaint.MaskFilter = _glowFilter;
        canvas.DrawPath(_path, _glowPaint);

        _beamPaint.Color = beam.WithAlpha(200);
        _beamPaint.StrokeWidth = BeamWidth;
        canvas.DrawPath(_path, _beamPaint);
    }

    public void Dispose()
    {
        _gridPaint.Dispose();
        _glowPaint.Dispose();
        _beamPaint.Dispose();
        _path.Dispose();
        _glowFilter?.Dispose();
    }

    /// <summary>Lineare Farbe → sRGB-SKColor.</summary>
    public static SKColor ToSkColor(LinearColor c)
    {
        static byte ToSrgb(float v)
        {
            v = Math.Clamp(v, 0f, 1f);
            var s = v <= 0.0031308f ? v * 12.92f : (1.055f * MathF.Pow(v, 1f / 2.4f)) - 0.055f;
            return (byte)Math.Round(s * 255f);
        }

        return new SKColor(ToSrgb(c.R), ToSrgb(c.G), ToSrgb(c.B));
    }

    private void DrawGrid(SKCanvas canvas, float cx, float cy, float size)
    {
        // 8×8-Raster wie ein klassisches Scope-Graticule, Mittelachsen etwas heller.
        for (var i = -4; i <= 4; i++)
        {
            var o = i / 4f * size;
            _gridPaint.Color = new SKColor(255, 255, 255, (byte)(i == 0 ? 40 : 18));
            canvas.DrawLine(cx + o, cy - size, cx + o, cy + size, _gridPaint);
            canvas.DrawLine(cx - size, cy + o, cx + size, cy + o, _gridPaint);
        }
    }
}
