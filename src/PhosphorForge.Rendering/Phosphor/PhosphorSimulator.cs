using System.Numerics;
using PhosphorForge.Core.Engine;

namespace PhosphorForge.Rendering.Phosphor;

/// <summary>
/// Physikalisch inspirierte Phosphor-Simulation auf der CPU:
/// <list type="number">
/// <item>Strahl zwischen aufeinanderfolgenden Samples; die Energie pro Sample-Intervall ist konstant,
///   verteilt sich aber über die Segmentlänge → langsamer Strahl = hell, schneller Strahl/Sprung = dunkel.</item>
/// <item>Additive Akkumulation in einem HDR-Float-Puffer mit gaußförmigem Strahlprofil.</item>
/// <item>Exponentielles Nachleuchten (Persistence) pro Frame.</item>
/// <item>Mehrstufiger Bloom (Downsample-Kette + Blur + Upsample).</item>
/// <item>Tonemapping über eine Lookup-Tabelle in 32-Bit BGRA, optional CRT-Look.</item>
/// </list>
/// Nicht thread-sicher; ein Simulator gehört genau einem Renderer/Thread.
/// </summary>
public sealed class PhosphorSimulator
{
    private const float ReferencePersistenceMs = 60f;
    private const float EnergyScale = 120f;
    private const float StepPixels = 0.6f;
    private const int MaxStepsPerFrame = 1_500_000;
    private const int BloomLevels = 4;

    private readonly PhosphorTonemap _tonemap = new();
    private readonly BloomPyramid _bloom = new(BloomLevels);
    private float[] _accum = [];
    private BeamKernel? _kernel;
    private ScopeSample _last;
    private bool _hasLast;
    private uint _noiseState = 0x9E3779B9u;

    public int Width { get; private set; }

    public int Height { get; private set; }

    /// <summary>HDR-Akkumulationspuffer (Zeilen hintereinander). Für Tests und Video-Export.</summary>
    public ReadOnlySpan<float> Accumulation => _accum;

    /// <summary>Pixel pro Einheit: x ∈ [-1, 1] entspricht ±Scale Pixeln um die Mitte.</summary>
    public float PixelScale(float zoom) => Math.Min(Width, Height) * 0.46f * zoom;

    /// <summary>Passt die Puffergröße an. Inhalt wird dabei gelöscht.</summary>
    public void Resize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        if (width == Width && height == Height)
        {
            return;
        }

        Width = width;
        Height = height;
        _accum = new float[width * height];
        _bloom.Resize(width, height);
        _hasLast = false;
    }

    public void Clear()
    {
        Array.Clear(_accum);
        _hasLast = false;
    }

    /// <summary>Lässt das Bild um <paramref name="seconds"/> nachleuchten (exponentielles Abklingen).</summary>
    public void Decay(double seconds, float persistenceMs)
    {
        if (seconds <= 0)
        {
            return;
        }

        var tau = Math.Max(1.0, persistenceMs) / 1000.0;
        var factor = (float)Math.Exp(-seconds / tau);
        Scale(_accum, factor);
    }

    /// <summary>Zeichnet den Strahl entlang der neuen Samples in den HDR-Puffer.</summary>
    public void Deposit(ReadOnlySpan<ScopeSample> samples, int sampleRate, PhosphorSettings settings, float pixelRatio = 1f)
    {
        if (samples.Length == 0 || Width == 0)
        {
            return;
        }

        var sigma = Math.Max(0.35f, settings.BeamWidth * 0.5f * pixelRatio);
        if (_kernel is null || Math.Abs(_kernel.Sigma - sigma) > 1e-3f)
        {
            _kernel = new BeamKernel(sigma);
        }

        var scale = PixelScale(settings.Zoom);
        var cx = Width * 0.5f;
        var cy = Height * 0.5f;
        var minDim = Math.Min(Width, Height);

        // Energie pro Sample-Intervall. Normiert auf Bildgröße, Strahlbreite und Nachleuchtzeit,
        // damit die Grundhelligkeit beim Ändern dieser Regler ungefähr gleich bleibt.
        var persistenceNorm = ReferencePersistenceMs / Math.Max(1f, settings.PersistenceMs);
        var energyPerSample = settings.Intensity * minDim * _kernel.Sigma * EnergyScale * persistenceNorm / sampleRate;

        // Gesamte Wegstrecke abschätzen, um die Schrittweite bei extremen Signalen zu begrenzen.
        double totalLength = 0;
        var prev = _hasLast ? _last : samples[0];
        for (var i = 0; i < samples.Length; i++)
        {
            var s = samples[i];
            var dx = (s.X - prev.X) * scale;
            var dy = (s.Y - prev.Y) * scale;
            totalLength += MathF.Sqrt((dx * dx) + (dy * dy));
            prev = s;
        }

        // Schrittweite relativ zur Strahlbreite: dichter als ~0,75 σ bringt sichtbar nichts mehr.
        var step = (float)Math.Max(Math.Max(StepPixels, _kernel.Sigma * 0.75f), totalLength / MaxStepsPerFrame);

        var p = _hasLast ? _last : samples[0];
        var px = cx + (p.X * scale);
        var py = cy - (p.Y * scale);
        var start = _hasLast ? 0 : 1;
        if (!_hasLast)
        {
            Splat(px, py, energyPerSample * 0.5f);
        }

        for (var i = start; i < samples.Length; i++)
        {
            var s = samples[i];
            var qx = cx + (s.X * scale);
            var qy = cy - (s.Y * scale);
            var dx = qx - px;
            var dy = qy - py;
            var len = MathF.Sqrt((dx * dx) + (dy * dy));
            var steps = Math.Max(1, (int)MathF.Ceiling(len / step));
            var e = energyPerSample / steps;
            var sx = dx / steps;
            var sy = dy / steps;
            // Punkte in der Mitte der Teilstücke: Strecke ohne doppelte Endpunkte abdecken.
            var x = px + (sx * 0.5f);
            var y = py + (sy * 0.5f);
            for (var k = 0; k < steps; k++)
            {
                Splat(x, y, e);
                x += sx;
                y += sy;
            }

            px = qx;
            py = qy;
        }

        _last = samples[^1];
        _hasLast = true;
    }

    /// <summary>Unterbricht den Strahl (z. B. nach Stopp), damit keine Linie vom alten Punkt gezogen wird.</summary>
    public void BreakBeam() => _hasLast = false;

    /// <summary>Berechnet Bloom und schreibt das fertige Bild als BGRA (Premultiplied, Alpha 255).</summary>
    public void Render(Span<uint> destination, int destinationStride, PhosphorSettings settings)
    {
        if (Width == 0)
        {
            return;
        }

        _tonemap.Update(settings.Look);
        if (settings.Glow > 0.001f)
        {
            _bloom.Compute(_accum, Width, Height);
        }

        _noiseState = (_noiseState * 1664525u) + 1013904223u;
        _tonemap.Apply(_accum, _bloom, Width, Height, destination, destinationStride, settings, _noiseState);
    }

    /// <summary>Vektorisiertes Multiplizieren (Nachleuchten).</summary>
    internal static void Scale(Span<float> data, float factor)
    {
        if (factor >= 1f)
        {
            return;
        }

        var vectors = System.Runtime.InteropServices.MemoryMarshal.Cast<float, Vector<float>>(data);
        var f = new Vector<float>(factor);
        for (var i = 0; i < vectors.Length; i++)
        {
            vectors[i] *= f;
        }

        for (var i = vectors.Length * Vector<float>.Count; i < data.Length; i++)
        {
            data[i] *= factor;
        }
    }

    private void Splat(float x, float y, float energy)
    {
        var k = _kernel!;
        var r = k.Radius;
        var ix = (int)MathF.Floor(x);
        var iy = (int)MathF.Floor(y);
        if (ix + r < 0 || iy + r < 0 || ix - r >= Width || iy - r >= Height)
        {
            return;
        }

        var phx = Math.Clamp((int)((x - ix) * BeamKernel.Phases), 0, BeamKernel.Phases - 1);
        var phy = Math.Clamp((int)((y - iy) * BeamKernel.Phases), 0, BeamKernel.Phases - 1);
        var wxBase = phx * k.Size;
        var wyBase = phy * k.Size;
        var weights = k.Weights;

        var x0 = Math.Max(0, ix - r);
        var x1 = Math.Min(Width - 1, ix + r);
        var y0 = Math.Max(0, iy - r);
        var y1 = Math.Min(Height - 1, iy + r);
        var accum = _accum;
        for (var row = y0; row <= y1; row++)
        {
            var wy = weights[wyBase + (row - iy + r)] * energy;
            var rowOffset = row * Width;
            var wi = wxBase + (x0 - ix + r);
            for (var col = x0; col <= x1; col++, wi++)
            {
                accum[rowOffset + col] += weights[wi] * wy;
            }
        }
    }
}
