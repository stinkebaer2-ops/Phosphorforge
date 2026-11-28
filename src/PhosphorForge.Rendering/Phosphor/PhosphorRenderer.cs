using System.Runtime.InteropServices;
using PhosphorForge.Core.Engine;
using SkiaSharp;

namespace PhosphorForge.Rendering.Phosphor;

/// <summary>
/// Kombiniert <see cref="PhosphorSimulator"/> mit SkiaSharp: hält die interne Auflösung,
/// schreibt das Tonemapping direkt in ein SKBitmap, skaliert es auf die Ausgabe und legt das Raster darüber.
/// Wird sowohl live (UI) als auch offline (Video-Export) verwendet.
/// </summary>
public sealed class PhosphorRenderer : IDisposable
{
    private readonly PhosphorSimulator _sim = new();
    private readonly SKPaint _imagePaint = new() { IsAntialias = false };
    private readonly SKPaint _gridPaint = new() { IsAntialias = false, StrokeWidth = 1 };
    private readonly SKSamplingOptions _sampling = new(SKFilterMode.Linear, SKMipmapMode.None);
    private SKBitmap? _bitmap;
    private float _autoScale = 1f;
    private double _smoothedMs;
    private long _lastAdaptTicks;

    public PhosphorSettings Settings { get; } = new();

    public PhosphorSimulator Simulator => _sim;

    /// <summary>Geglättete Rechenzeit pro Frame in Millisekunden.</summary>
    public double FrameMilliseconds => _smoothedMs;

    /// <summary>Verhältnis interne Auflösung / Ausgabeauflösung beim letzten Frame.</summary>
    public float InternalScale { get; private set; } = 1f;

    /// <summary>
    /// Simuliert <paramref name="elapsedSeconds"/> Zeit mit den neuen Samples und zeichnet das Ergebnis.
    /// </summary>
    public void RenderFrame(SKCanvas canvas, int width, int height, ReadOnlySpan<ScopeSample> newSamples, int sampleRate, double elapsedSeconds)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        EnsureSize(width, height);
        _sim.Decay(elapsedSeconds, Settings.PersistenceMs);
        _sim.Deposit(newSamples, sampleRate, Settings, InternalScale);
        Present(canvas, width, height);
        AdaptQuality(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    /// <summary>Zeichnet den aktuellen Zustand, ohne zu simulieren (z. B. bei Größenänderung).</summary>
    public void Present(SKCanvas canvas, int width, int height)
    {
        EnsureSize(width, height);
        var bmp = _bitmap!;
        var pixels = MemoryMarshal.Cast<byte, uint>(bmp.GetPixelSpan());
        _sim.Render(pixels, bmp.RowBytes / 4, Settings);
        bmp.NotifyPixelsChanged();

        canvas.Clear(SKColors.Black);
        // Ohne Kopie: das Bild verweist direkt auf die Bitmap-Pixel.
        using (var pixmap = bmp.PeekPixels())
        using (var image = SKImage.FromPixels(pixmap))
        {
            if (bmp.Width == width && bmp.Height == height)
            {
                canvas.DrawImage(image, 0, 0);
            }
            else
            {
                canvas.DrawImage(image, new SKRect(0, 0, width, height), _sampling, _imagePaint);
            }
        }

        if (Settings.ShowGrid)
        {
            DrawGrid(canvas, width, height);
        }
    }

    /// <summary>Bild löschen und Strahl unterbrechen (z. B. nach Stopp).</summary>
    public void Clear() => _sim.Clear();

    public void Dispose()
    {
        _bitmap?.Dispose();
        _imagePaint.Dispose();
        _gridPaint.Dispose();
    }

    private void AdaptQuality(double ms)
    {
        _smoothedMs = _smoothedMs <= 0 ? ms : _smoothedMs + ((ms - _smoothedMs) * 0.1);
        if (!Settings.AutoQuality)
        {
            _autoScale = 1f;
            return;
        }

        // Höchstens einmal pro Sekunde anpassen: eine Größenänderung löscht das Nachleuchten.
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (System.Diagnostics.Stopwatch.GetElapsedTime(_lastAdaptTicks, now).TotalSeconds < 1.0)
        {
            return;
        }

        var budget = Settings.FrameBudgetMs;
        var next = _autoScale;
        if (_smoothedMs > budget)
        {
            next = Math.Max(0.5f, _autoScale * 0.85f);
        }
        else if (_smoothedMs < budget * 0.5)
        {
            next = Math.Min(1f, _autoScale * 1.1f);
        }

        if (Math.Abs(next - _autoScale) > 0.01f)
        {
            _autoScale = next;
            _lastAdaptTicks = now;
        }
    }

    private void EnsureSize(int width, int height)
    {
        var scale = Math.Clamp(Settings.ResolutionScale, 0.25f, 1f) * _autoScale;
        var pixels = (double)width * height * scale * scale;
        if (pixels > Settings.MaxInternalPixels)
        {
            scale *= (float)Math.Sqrt(Settings.MaxInternalPixels / pixels);
        }

        var iw = Math.Max(16, (int)Math.Round(width * scale));
        var ih = Math.Max(16, (int)Math.Round(height * scale));
        InternalScale = iw / (float)width;
        if (_bitmap is null || _bitmap.Width != iw || _bitmap.Height != ih)
        {
            _bitmap?.Dispose();
            _bitmap = new SKBitmap(new SKImageInfo(iw, ih, SKColorType.Bgra8888, SKAlphaType.Premul));
            _sim.Resize(iw, ih);
        }
    }

    private void DrawGrid(SKCanvas canvas, int width, int height)
    {
        // Graticule in Bildschirmauflösung (scharf), leicht in Strahlfarbe getönt.
        var size = Math.Min(width, height) * 0.46f * Settings.Zoom;
        var cx = width * 0.5f;
        var cy = height * 0.5f;
        var tint = SimpleScopeRenderer.ToSkColor(Settings.Look.Beam);
        for (var i = -4; i <= 4; i++)
        {
            var o = i / 4f * size;
            _gridPaint.Color = Blend(tint, i == 0 ? (byte)46 : (byte)24);
            canvas.DrawLine(cx + o, cy - size, cx + o, cy + size, _gridPaint);
            canvas.DrawLine(cx - size, cy + o, cx + size, cy + o, _gridPaint);
        }

        // Feine Teilstriche auf den Mittelachsen
        _gridPaint.Color = Blend(tint, 46);
        for (var i = -20; i <= 20; i++)
        {
            var o = i / 20f * size;
            canvas.DrawLine(cx + o, cy - 3, cx + o, cy + 3, _gridPaint);
            canvas.DrawLine(cx - 3, cy + o, cx + 3, cy + o, _gridPaint);
        }
    }

    private static SKColor Blend(SKColor tint, byte alpha) =>
        new((byte)((tint.Red + 255) / 2), (byte)((tint.Green + 255) / 2), (byte)((tint.Blue + 255) / 2), alpha);
}
