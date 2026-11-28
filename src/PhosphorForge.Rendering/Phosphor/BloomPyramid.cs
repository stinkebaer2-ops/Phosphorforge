namespace PhosphorForge.Rendering.Phosphor;

/// <summary>
/// Bloom über eine Bildpyramide: 2×-Downsampling in mehreren Stufen, jede Stufe weichgezeichnet,
/// dann von grob nach fein aufaddiert. Ergebnis liegt in Stufe 0 (halbe Auflösung).
/// Große Radien kosten so nur wenig Rechenzeit.
/// </summary>
internal sealed class BloomPyramid
{
    private readonly int _levels;
    private readonly float[][] _data;
    private readonly float[][] _temp;
    private readonly int[] _w;
    private readonly int[] _h;

    public BloomPyramid(int levels)
    {
        _levels = levels;
        _data = new float[levels][];
        _temp = new float[levels][];
        _w = new int[levels];
        _h = new int[levels];
        for (var i = 0; i < levels; i++)
        {
            _data[i] = [];
            _temp[i] = [];
        }
    }

    public int Levels => _levels;

    /// <summary>Breite der Ergebnisstufe (halbe Quellbreite).</summary>
    public int Width => _w[0];

    public int Height => _h[0];

    public float[] Result => _data[0];

    public void Resize(int width, int height)
    {
        var w = width;
        var h = height;
        for (var i = 0; i < _levels; i++)
        {
            w = Math.Max(1, (w + 1) / 2);
            h = Math.Max(1, (h + 1) / 2);
            _w[i] = w;
            _h[i] = h;
            _data[i] = new float[w * h];
            _temp[i] = new float[w * h];
        }
    }

    public void Compute(float[] source, int width, int height)
    {
        Downsample(source, width, height, _data[0], _w[0], _h[0]);
        for (var i = 1; i < _levels; i++)
        {
            Downsample(_data[i - 1], _w[i - 1], _h[i - 1], _data[i], _w[i], _h[i]);
        }

        for (var i = 0; i < _levels; i++)
        {
            Blur(_data[i], _temp[i], _w[i], _h[i]);
        }

        for (var i = _levels - 2; i >= 0; i--)
        {
            UpsampleAdd(_data[i + 1], _w[i + 1], _h[i + 1], _data[i], _w[i], _h[i]);
        }
    }

    /// <summary>Bilineares Lesen der Ergebnisstufe an Quellkoordinaten (volle Auflösung).</summary>
    public float Sample(float sourceX, float sourceY)
    {
        var w = _w[0];
        var h = _h[0];
        var x = Math.Clamp((sourceX * 0.5f) - 0.5f, 0f, w - 1);
        var y = Math.Clamp((sourceY * 0.5f) - 0.5f, 0f, h - 1);
        var x0 = (int)x;
        var y0 = (int)y;
        var x1 = Math.Min(x0 + 1, w - 1);
        var y1 = Math.Min(y0 + 1, h - 1);
        var fx = x - x0;
        var fy = y - y0;
        var d = _data[0];
        var a = d[(y0 * w) + x0] + ((d[(y0 * w) + x1] - d[(y0 * w) + x0]) * fx);
        var b = d[(y1 * w) + x0] + ((d[(y1 * w) + x1] - d[(y1 * w) + x0]) * fx);
        return a + ((b - a) * fy);
    }

    private static void Downsample(float[] src, int sw, int sh, float[] dst, int dw, int dh)
    {
        Rows(dh, y =>
        {
            var sy0 = Math.Min(2 * y, sh - 1);
            var sy1 = Math.Min((2 * y) + 1, sh - 1);
            var r0 = sy0 * sw;
            var r1 = sy1 * sw;
            var o = y * dw;
            for (var x = 0; x < dw; x++)
            {
                var sx0 = Math.Min(2 * x, sw - 1);
                var sx1 = Math.Min((2 * x) + 1, sw - 1);
                dst[o + x] = 0.25f * (src[r0 + sx0] + src[r0 + sx1] + src[r1 + sx0] + src[r1 + sx1]);
            }
        });
    }

    // Separierbarer 5-Tap-Binomialfilter [1 4 6 4 1] / 16 (σ ≈ 1 je Stufe; die Pyramide sorgt für die Breite).
    private static void Blur(float[] data, float[] temp, int w, int h)
    {
        for (var pass = 0; pass < 1; pass++)
        {
            Rows(h, y =>
            {
                var o = y * w;
                for (var x = 0; x < w; x++)
                {
                    var xm2 = Math.Max(x - 2, 0);
                    var xm1 = Math.Max(x - 1, 0);
                    var xp1 = Math.Min(x + 1, w - 1);
                    var xp2 = Math.Min(x + 2, w - 1);
                    temp[o + x] = ((data[o + xm2] + data[o + xp2]) * 0.0625f) + ((data[o + xm1] + data[o + xp1]) * 0.25f) + (data[o + x] * 0.375f);
                }
            });
            Rows(h, y =>
            {
                var ym2 = Math.Max(y - 2, 0) * w;
                var ym1 = Math.Max(y - 1, 0) * w;
                var yp1 = Math.Min(y + 1, h - 1) * w;
                var yp2 = Math.Min(y + 2, h - 1) * w;
                var o = y * w;
                for (var x = 0; x < w; x++)
                {
                    data[o + x] = ((temp[ym2 + x] + temp[yp2 + x]) * 0.0625f) + ((temp[ym1 + x] + temp[yp1 + x]) * 0.25f) + (temp[o + x] * 0.375f);
                }
            });
        }
    }

    private static void UpsampleAdd(float[] coarse, int cw, int ch, float[] fine, int fw, int fh)
    {
        Rows(fh, y =>
        {
            var cy = Math.Clamp((y * 0.5f) - 0.25f, 0f, ch - 1);
            var y0 = (int)cy;
            var y1 = Math.Min(y0 + 1, ch - 1);
            var fy = cy - y0;
            var o = y * fw;
            for (var x = 0; x < fw; x++)
            {
                var cx = Math.Clamp((x * 0.5f) - 0.25f, 0f, cw - 1);
                var x0 = (int)cx;
                var x1 = Math.Min(x0 + 1, cw - 1);
                var fx = cx - x0;
                var a = coarse[(y0 * cw) + x0] + ((coarse[(y0 * cw) + x1] - coarse[(y0 * cw) + x0]) * fx);
                var b = coarse[(y1 * cw) + x0] + ((coarse[(y1 * cw) + x1] - coarse[(y1 * cw) + x0]) * fx);
                fine[o + x] += a + ((b - a) * fy);
            }
        });
    }

    internal static void Rows(int height, Action<int> body)
    {
        if (height < 96)
        {
            for (var y = 0; y < height; y++)
            {
                body(y);
            }

            return;
        }

        // In Bändern parallelisieren: weniger Scheduling-Overhead als eine Aufgabe pro Zeile.
        var bands = Math.Min(Environment.ProcessorCount * 2, height / 16);
        Parallel.For(0, bands, band =>
        {
            var y0 = (int)((long)height * band / bands);
            var y1 = (int)((long)height * (band + 1) / bands);
            for (var y = y0; y < y1; y++)
            {
                body(y);
            }
        });
    }
}
