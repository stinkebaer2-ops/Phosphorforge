namespace PhosphorForge.Rendering.Phosphor;

/// <summary>
/// Tonemapping HDR-Energie → BGRA über eine Lookup-Tabelle.
/// Die Phosphorfarbe sättigt weich (1 − e^−x); sehr helle Stellen laufen Richtung Kernfarbe (fast weiß),
/// wie bei einem echten überstrahlten Leuchtschirm.
/// </summary>
internal sealed class PhosphorTonemap
{
    private const int LutSize = 4096;
    private const float MaxEnergy = 48f;
    private const float BloomWeight = 0.45f;

    private readonly uint[] _lut = new uint[LutSize];
    private PhosphorLook? _look;

    public void Update(PhosphorLook look)
    {
        if (ReferenceEquals(look, _look) || look == _look)
        {
            return;
        }

        _look = look;
        for (var i = 0; i < LutSize; i++)
        {
            var t = i / (float)(LutSize - 1);
            var v = t * t * MaxEnergy; // quadratisch: feine Abstufung im Dunkeln
            _lut[i] = Map(v, look);
        }
    }

    /// <summary>Farbe für Energie <paramref name="v"/> (für Tests direkt nutzbar).</summary>
    internal static uint Map(float v, PhosphorLook look)
    {
        var hot = MathF.Max(0f, v - 1.2f) * 0.35f;
        var r = 1f - MathF.Exp(-((look.Beam.R * v) + (look.Core.R * hot)));
        var g = 1f - MathF.Exp(-((look.Beam.G * v) + (look.Core.G * hot)));
        var b = 1f - MathF.Exp(-((look.Beam.B * v) + (look.Core.B * hot)));
        return 0xFF000000u | ((uint)ToSrgb8(r) << 16) | ((uint)ToSrgb8(g) << 8) | ToSrgb8(b);
    }

    public void Apply(float[] accum, BloomPyramid bloom, int width, int height, Span<uint> destination, int stride, PhosphorSettings settings, uint seed)
    {
        var lut = _lut;
        var glow = Math.Clamp(settings.Glow, 0f, 4f) * BloomWeight / bloom.Levels;
        var useGlow = glow > 0.0001f;
        var lutScale = (LutSize - 1) / MathF.Sqrt(MaxEnergy);

        if (destination.Length < ((height - 1) * stride) + width)
        {
            throw new ArgumentException("Zielpuffer zu klein.", nameof(destination));
        }

        // Span kann nicht in Lambdas; daher über einen Pinned-Pointer parallelisieren.
        unsafe
        {
            fixed (uint* destPtr = destination)
            {
                var dp = (nint)destPtr;
                if (!settings.Crt)
                {
                    PrepareColumns(width, bloom.Width);
                    var bx0 = _bx0;
                    var bx1 = _bx1;
                    var bfx = _bfx;
                    var bw = bloom.Width;
                    var bh = bloom.Height;
                    var bd = bloom.Result;
                    BloomPyramid.Rows(height, y =>
                    {
                        var row = (uint*)dp + (y * stride);
                        var o = y * width;
                        if (!useGlow)
                        {
                            for (var x = 0; x < width; x++)
                            {
                                row[x] = lut[LutIndex(accum[o + x], lutScale)];
                            }

                            return;
                        }

                        // Bilineares Lesen der halb aufgelösten Bloom-Stufe, Zeilenanteile vorab berechnet.
                        var by = Math.Clamp((y * 0.5f) - 0.25f, 0f, bh - 1);
                        var y0 = (int)by;
                        var fy = by - y0;
                        var r0 = y0 * bw;
                        var r1 = Math.Min(y0 + 1, bh - 1) * bw;
                        for (var x = 0; x < width; x++)
                        {
                            var c0 = bx0[x];
                            var c1 = bx1[x];
                            var fx = bfx[x];
                            var a = bd[r0 + c0] + ((bd[r0 + c1] - bd[r0 + c0]) * fx);
                            var b = bd[r1 + c0] + ((bd[r1 + c1] - bd[r1 + c0]) * fx);
                            var v = accum[o + x] + ((a + ((b - a) * fy)) * glow);
                            row[x] = lut[LutIndex(v, lutScale)];
                        }
                    });
                }
                else
                {
                    var curvature = Math.Clamp(settings.Curvature, 0f, 1f) * 0.12f;
                    var noise = Math.Clamp(settings.Noise, 0f, 1f) * 0.06f;
                    var hw = width * 0.5f;
                    var hh = height * 0.5f;
                    BloomPyramid.Rows(height, y =>
                    {
                        var row = (uint*)dp + (y * stride);
                        var ny = ((y + 0.5f) / hh) - 1f;
                        var scan = 0.9f + (0.1f * MathF.Cos((y & 3) * MathF.PI * 0.5f)); // feine Zeilenstruktur
                        var rng = seed ^ (uint)(y * 2654435761u);
                        for (var x = 0; x < width; x++)
                        {
                            var nx = ((x + 0.5f) / hw) - 1f;
                            var r2 = (nx * nx) + (ny * ny);
                            var k = 1f + (curvature * r2);
                            var sx = ((nx * k) + 1f) * hw;
                            var sy = ((ny * k) + 1f) * hh;
                            if (sx < 0 || sy < 0 || sx >= width || sy >= height)
                            {
                                row[x] = 0xFF000000u;
                                continue;
                            }

                            var v = accum[((int)sy * width) + (int)sx];
                            if (useGlow)
                            {
                                v += bloom.Sample(sx, sy) * glow;
                            }

                            rng ^= rng << 13;
                            rng ^= rng >> 17;
                            rng ^= rng << 5;
                            var n = ((rng & 0xFFFF) / 65535f) - 0.5f;
                            v = (v * scan * (1f - (0.28f * r2))) + (n * noise) + (noise * 0.25f);
                            row[x] = lut[LutIndex(v, lutScale)];
                        }
                    });
                }
            }
        }
    }

    private int[] _bx0 = [];
    private int[] _bx1 = [];
    private float[] _bfx = [];

    private void PrepareColumns(int width, int bloomWidth)
    {
        if (_bx0.Length == width && _preparedBloomWidth == bloomWidth)
        {
            return;
        }

        _bx0 = new int[width];
        _bx1 = new int[width];
        _bfx = new float[width];
        _preparedBloomWidth = bloomWidth;
        for (var x = 0; x < width; x++)
        {
            var bx = Math.Clamp((x * 0.5f) - 0.25f, 0f, bloomWidth - 1);
            _bx0[x] = (int)bx;
            _bx1[x] = Math.Min(_bx0[x] + 1, bloomWidth - 1);
            _bfx[x] = bx - _bx0[x];
        }
    }

    private int _preparedBloomWidth;

    private static int LutIndex(float v, float lutScale)
    {
        if (!(v > 0f))
        {
            return 0;
        }

        var idx = (int)(MathF.Sqrt(v) * lutScale);
        return idx >= LutSize ? LutSize - 1 : idx;
    }

    private static byte ToSrgb8(float v)
    {
        v = Math.Clamp(v, 0f, 1f);
        var s = v <= 0.0031308f ? v * 12.92f : (1.055f * MathF.Pow(v, 1f / 2.4f)) - 0.055f;
        return (byte)MathF.Round(s * 255f);
    }
}
