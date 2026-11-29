#:property PublishAot=false
// Erzeugt das App-Icon: assets/icon.svg (Vektor), assets/PhosphorForge.ico (16–256 px) und assets/icon-256.png.
// Motiv: eine leuchtende 3:2-Lissajous-Figur auf einem dunklen Bildschirm mit feinem Raster.
// Aufruf im Repo-Ordner: dotnet run build/IconFactory.cs
using System.Globalization;
using System.IO.Compression;
using System.Text;

var root = Directory.GetCurrentDirectory();
if (!File.Exists(Path.Combine(root, "PhosphorForge.sln")))
{
    Console.Error.WriteLine("Bitte im Repo-Ordner (neben PhosphorForge.sln) ausführen.");
    return 1;
}

var assets = Path.Combine(root, "assets");
Directory.CreateDirectory(assets);

// Kurve in Einheitskoordinaten (-1..1), y nach oben.
const int CurvePoints = 720;
var curve = new (double X, double Y)[CurvePoints + 1];
for (var i = 0; i <= CurvePoints; i++)
{
    var t = Math.Tau * i / CurvePoints;
    curve[i] = (0.62 * Math.Sin((3 * t) + (Math.PI / 2)), 0.62 * Math.Sin(2 * t));
}

// ---------------------------------------------------------------- PNG/ICO
int[] sizes = [16, 24, 32, 48, 64, 128, 256];
var images = sizes.Select(s => (Size: s, Rgba: Render(s))).ToList();
File.WriteAllBytes(Path.Combine(assets, "icon-256.png"), Png(256, images[^1].Rgba));
File.WriteAllBytes(Path.Combine(assets, "PhosphorForge.ico"), Ico(images));

// ---------------------------------------------------------------- SVG
File.WriteAllText(Path.Combine(assets, "icon.svg"), Svg(), new UTF8Encoding(false));
Console.WriteLine($"Icon geschrieben: {assets}");
return 0;

byte[] Render(int size)
{
    var rgba = new byte[size * size * 4];
    var scale = size / 2.0;
    var small = size <= 32;
    var lineHalf = Math.Max(0.55, size * (small ? 0.045 : 0.022)); // halbe Strichbreite in Pixeln
    var glowRadius = size * 0.06;
    var corner = size * 0.2;

    // Kurve in Pixelkoordinaten.
    var pts = curve.Select(p => (X: scale + (p.X * scale), Y: scale - (p.Y * scale))).ToArray();

    for (var py = 0; py < size; py++)
    {
        for (var px = 0; px < size; px++)
        {
            var x = px + 0.5;
            var y = py + 0.5;

            // Abgerundetes Quadrat (Signed Distance), weiche Kante über 1 Pixel.
            var qx = Math.Abs(x - scale) - (scale - corner - 0.5);
            var qy = Math.Abs(y - scale) - (scale - corner - 0.5);
            var outside = Math.Sqrt(Math.Pow(Math.Max(qx, 0), 2) + Math.Pow(Math.Max(qy, 0), 2)) + Math.Min(Math.Max(qx, qy), 0) - corner;
            var bgAlpha = Math.Clamp(0.5 - outside, 0, 1);
            if (bgAlpha <= 0)
            {
                continue;
            }

            // Hintergrund: dunkles Grün, zur Mitte leicht heller (Bildröhre).
            var r = Math.Sqrt(Math.Pow((x - scale) / scale, 2) + Math.Pow((y - scale) / scale, 2));
            var shade = 1 - (0.55 * Math.Min(r, 1.2));
            double cr = 0.030 * shade, cg = 0.075 * shade, cb = 0.055 * shade;

            // Raster (nur ab 48 px, sonst unruhig).
            if (size >= 48)
            {
                var step = size / 6.0;
                var gx = Math.Abs(((x - scale) / step) - Math.Round((x - scale) / step)) * step;
                var gy = Math.Abs(((y - scale) / step) - Math.Round((y - scale) / step)) * step;
                var grid = Math.Max(Math.Clamp(0.8 - gx, 0, 1), Math.Clamp(0.8 - gy, 0, 1)) * 0.10;
                cr += grid * 0.4;
                cg += grid;
                cb += grid * 0.6;
            }

            // Abstand zur Kurve.
            var d = double.MaxValue;
            for (var i = 0; i < pts.Length - 1; i++)
            {
                d = Math.Min(d, SegmentDistance(x, y, pts[i], pts[i + 1]));
            }

            var glow = Math.Exp(-Math.Pow(d / glowRadius, 2)) * 0.55;
            var line = Math.Clamp(lineHalf + 0.5 - d, 0, 1);
            var core = Math.Clamp((lineHalf * 0.45) + 0.5 - d, 0, 1) * (small ? 0.35 : 0.8);

            // Phosphorgrün (#3CFF6E) mit hellem Kern.
            cr += (glow * 0.24) + (line * 0.24) + (core * 0.6);
            cg += (glow * 1.00) + (line * 1.00) + (core * 0.2);
            cb += (glow * 0.43) + (line * 0.43) + (core * 0.5);

            var o = ((py * size) + px) * 4;
            rgba[o] = ToByte(cr);
            rgba[o + 1] = ToByte(cg);
            rgba[o + 2] = ToByte(cb);
            rgba[o + 3] = ToByte(bgAlpha);
        }
    }

    return rgba;
}

static double SegmentDistance(double x, double y, (double X, double Y) a, (double X, double Y) b)
{
    var dx = b.X - a.X;
    var dy = b.Y - a.Y;
    var len2 = (dx * dx) + (dy * dy);
    var t = len2 > 0 ? Math.Clamp((((x - a.X) * dx) + ((y - a.Y) * dy)) / len2, 0, 1) : 0;
    var px = a.X + (t * dx) - x;
    var py = a.Y + (t * dy) - y;
    return Math.Sqrt((px * px) + (py * py));
}

static byte ToByte(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);

static byte[] Png(int size, byte[] rgba)
{
    var raw = new byte[size * ((size * 4) + 1)];
    for (var y = 0; y < size; y++)
    {
        raw[y * ((size * 4) + 1)] = 0; // Filter: keiner
        Buffer.BlockCopy(rgba, y * size * 4, raw, (y * ((size * 4) + 1)) + 1, size * 4);
    }

    using var compressed = new MemoryStream();
    using (var z = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
    {
        z.Write(raw);
    }

    using var png = new MemoryStream();
    png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
    var header = new byte[13];
    WriteBigEndian(header, 0, size);
    WriteBigEndian(header, 4, size);
    header[8] = 8; // Bit je Kanal
    header[9] = 6; // RGBA
    Chunk(png, "IHDR", header);
    Chunk(png, "IDAT", compressed.ToArray());
    Chunk(png, "IEND", []);
    return png.ToArray();
}

static void Chunk(Stream s, string type, byte[] data)
{
    var len = new byte[4];
    WriteBigEndian(len, 0, data.Length);
    s.Write(len);
    var body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
    s.Write(body);
    var crc = new byte[4];
    WriteBigEndian(crc, 0, (int)Crc32(body));
    s.Write(crc);
}

static void WriteBigEndian(byte[] b, int at, int v)
{
    b[at] = (byte)(v >> 24);
    b[at + 1] = (byte)(v >> 16);
    b[at + 2] = (byte)(v >> 8);
    b[at + 3] = (byte)v;
}

static uint Crc32(byte[] data)
{
    var c = 0xFFFFFFFFu;
    foreach (var b in data)
    {
        c ^= b;
        for (var k = 0; k < 8; k++)
        {
            c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        }
    }

    return c ^ 0xFFFFFFFFu;
}

// ICO: kleine Größen als klassisches 32-Bit-DIB (überall lesbar), 256 px als PNG.
static byte[] Ico(List<(int Size, byte[] Rgba)> images)
{
    var payloads = images.Select(i => i.Size >= 256 ? Png(i.Size, i.Rgba) : Dib(i.Size, i.Rgba)).ToList();
    using var ms = new MemoryStream();
    using var w = new BinaryWriter(ms);
    w.Write((ushort)0);
    w.Write((ushort)1);
    w.Write((ushort)images.Count);
    var offset = 6 + (16 * images.Count);
    for (var i = 0; i < images.Count; i++)
    {
        var s = images[i].Size;
        w.Write((byte)(s >= 256 ? 0 : s));
        w.Write((byte)(s >= 256 ? 0 : s));
        w.Write((byte)0);
        w.Write((byte)0);
        w.Write((ushort)1);
        w.Write((ushort)32);
        w.Write(payloads[i].Length);
        w.Write(offset);
        offset += payloads[i].Length;
    }

    foreach (var p in payloads)
    {
        w.Write(p);
    }

    w.Flush();
    return ms.ToArray();
}

static byte[] Dib(int size, byte[] rgba)
{
    using var ms = new MemoryStream();
    using var w = new BinaryWriter(ms);
    w.Write(40);
    w.Write(size);
    w.Write(size * 2); // Farbbild + Maske
    w.Write((ushort)1);
    w.Write((ushort)32);
    w.Write(0);
    w.Write(0);
    w.Write(0);
    w.Write(0);
    w.Write(0);
    w.Write(0);
    for (var y = size - 1; y >= 0; y--) // von unten nach oben, BGRA
    {
        for (var x = 0; x < size; x++)
        {
            var o = ((y * size) + x) * 4;
            w.Write(rgba[o + 2]);
            w.Write(rgba[o + 1]);
            w.Write(rgba[o]);
            w.Write(rgba[o + 3]);
        }
    }

    var maskRow = ((size + 31) / 32) * 4;
    w.Write(new byte[maskRow * size]); // AND-Maske leer: Transparenz kommt aus dem Alphakanal
    w.Flush();
    return ms.ToArray();
}

string Svg()
{
    var inv = CultureInfo.InvariantCulture;
    var path = new StringBuilder();
    for (var i = 0; i < curve.Length; i++)
    {
        var x = 128 + (curve[i].X * 128);
        var y = 128 - (curve[i].Y * 128);
        path.Append(inv, $"{(i == 0 ? "M" : "L")}{x:0.##} {y:0.##}");
    }

    path.Append('Z');
    var grid = new StringBuilder();
    for (var k = 1; k < 6; k++)
    {
        var v = (256.0 * k / 6).ToString("0.##", inv);
        grid.Append(inv, $"<line x1=\"{v}\" y1=\"0\" x2=\"{v}\" y2=\"256\"/><line x1=\"0\" y1=\"{v}\" x2=\"256\" y2=\"{v}\"/>");
    }

    return $"""
        <svg xmlns="http://www.w3.org/2000/svg" width="256" height="256" viewBox="0 0 256 256">
          <title>PhosphorForge</title>
          <defs>
            <radialGradient id="screen" cx="50%" cy="50%" r="70%">
              <stop offset="0" stop-color="#08130e"/>
              <stop offset="1" stop-color="#030605"/>
            </radialGradient>
            <filter id="glow" x="-20%" y="-20%" width="140%" height="140%">
              <feGaussianBlur stdDeviation="6"/>
            </filter>
            <clipPath id="round"><rect width="256" height="256" rx="51.2"/></clipPath>
          </defs>
          <g clip-path="url(#round)">
            <rect width="256" height="256" fill="url(#screen)"/>
            <g stroke="#3cff6e" stroke-opacity="0.1" stroke-width="1.6">{grid}</g>
            <path d="{path}" fill="none" stroke="#3cff6e" stroke-width="10" stroke-opacity="0.6" filter="url(#glow)"/>
            <path d="{path}" fill="none" stroke="#3cff6e" stroke-width="5.6" stroke-linejoin="round"/>
            <path d="{path}" fill="none" stroke="#d8ffe0" stroke-width="2.2" stroke-opacity="0.8" stroke-linejoin="round"/>
          </g>
        </svg>

        """;
}
