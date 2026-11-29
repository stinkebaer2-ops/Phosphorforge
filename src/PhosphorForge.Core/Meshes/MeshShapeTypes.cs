using System.Numerics;
using System.Runtime.CompilerServices;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Geometry;
using PhosphorForge.Core.Import;
using PhosphorForge.Core.Shapes;

namespace PhosphorForge.Core.Meshes;

/// <summary>
/// Gemeinsame Basis für 3D-Shapes: Drahtgitter → Strahlzüge → zeitlich gleichmäßige 3D-Tabelle.
/// Drehung und Perspektive werden live pro Sample angewendet, damit sich Körper flüssig drehen.
/// </summary>
public abstract class MeshShapeTypeBase : ShapeType
{
    public const string Group3D = "3D";

    public override string Category => "3D";

    protected static IReadOnlyList<ParamDescriptor> ViewParams { get; } =
    [
        new("size", "Größe", 0, 1.5, 0.75, Group: Group3D),
        new("rotX", "Drehung X", -180, 180, 20, Unit: "°", Group: Group3D),
        new("rotY", "Drehung Y", -180, 180, 30, Unit: "°", Group: Group3D),
        new("rotZ", "Drehung Z", -180, 180, 0, Unit: "°", Group: Group3D),
        new("spinX", "Rotation X", -360, 360, 0, Unit: "°/s", Group: Group3D),
        new("spinY", "Rotation Y", -360, 360, 40, Unit: "°/s", Group: Group3D),
        new("spinZ", "Rotation Z", -360, 360, 0, Unit: "°/s", Group: Group3D),
        new("perspective", "Perspektive", 0, 1, 0.35, Group: Group3D),
    ];

    /// <summary>Liefert das (normalisierte) Drahtgitter der Shape.</summary>
    public abstract WireMesh GetMesh(ShapeDefinition shape);

    /// <summary>Geplante Strahlzüge in Raumkoordinaten (in Zeichenreihenfolge).</summary>
    public IReadOnlyList<List<Vector3>> GetStrokes(ShapeDefinition shape) =>
        StrokeCache.GetValue(GetMesh(shape), static m => StrokePlanner.OrderForDrawing(m, StrokePlanner.Plan(m)));

    // Planung ist bei großen Modellen teuer; Ergebnis je (unveränderlichem) Drahtgitter merken.
    private static readonly ConditionalWeakTable<WireMesh, List<List<Vector3>>> StrokeCache = new();

    public override ScenePart? CreateLivePart(ShapeDefinition shape, TimelineOptions timeline, Matrix3x2 transform)
    {
        var strokes = GetStrokes(shape);
        if (strokes.Count == 0)
        {
            return null;
        }

        return new MeshPart(
            MeshPart.BuildLut(strokes, timeline.BlankingSpeed, MeshPart.DefaultLutSize),
            View.From(shape),
            transform,
            shape.Get(CommonParams.TraceStart),
            shape.Get(CommonParams.TraceEnd));
    }

    /// <summary>Standbild (Zeit 0) als 2D-Pfade – für Vorschau, Export und Tests.</summary>
    public override PathSet Build(ShapeDefinition shape)
    {
        var view = View.From(shape);
        var set = new PathSet();
        foreach (var stroke in GetStrokes(shape))
        {
            var pts = stroke.Select(p => view.Project(p, 0)).ToList();
            var closed = pts.Count > 2 && stroke[0] == stroke[^1];
            if (closed)
            {
                pts.RemoveAt(pts.Count - 1);
            }

            set.Paths.Add(new Polyline(pts, closed));
        }

        return set;
    }

    /// <summary>Kamera-/Drehparameter einer 3D-Shape.</summary>
    public readonly record struct View(Vector3 RotationDeg, Vector3 SpinDegPerSec, float Size, float Perspective)
    {
        public static View From(ShapeDefinition s) => new(
            new Vector3(s.GetF("rotX"), s.GetF("rotY"), s.GetF("rotZ")),
            new Vector3(s.GetF("spinX"), s.GetF("spinY"), s.GetF("spinZ")),
            s.GetF("size"),
            s.GetF("perspective"));

        public Matrix4x4 RotationAt(double time)
        {
            const double toRad = Math.PI / 180;
            var ax = (float)(((RotationDeg.X + (SpinDegPerSec.X * time)) % 360) * toRad);
            var ay = (float)(((RotationDeg.Y + (SpinDegPerSec.Y * time)) % 360) * toRad);
            var az = (float)(((RotationDeg.Z + (SpinDegPerSec.Z * time)) % 360) * toRad);
            return Matrix4x4.CreateRotationX(ax) * Matrix4x4.CreateRotationY(ay) * Matrix4x4.CreateRotationZ(az);
        }

        public Vector2 Project(Vector3 p, double time) => MeshPart.Project(Vector3.Transform(p, RotationAt(time)), Size, Perspective);
    }
}

/// <summary>Einer der eingebauten Körper.</summary>
public sealed class BuiltinMeshShapeType : MeshShapeTypeBase
{
    public override string Id => "mesh";

    public override string DisplayName => "3D-Körper";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
        [ParamDescriptor.Choice("model", "Körper", BuiltinMeshes.Names), .. ViewParams];

    public override WireMesh GetMesh(ShapeDefinition shape) => BuiltinMeshes.Get(shape.GetI("model"));
}

/// <summary>Importiertes OBJ-Modell. Der Dateiinhalt wird in der Shape gespeichert (wie bei SVG).</summary>
public sealed class ObjMeshShapeType : MeshShapeTypeBase
{
    public const string ObjKey = "obj";
    public const string SourceNameKey = "source";

    /// <summary>Kleines eingebautes Beispiel (Haus), damit eine neue OBJ-Shape sofort etwas zeigt.</summary>
    public const string DefaultObj =
        "v -1 -1 -1\nv 1 -1 -1\nv 1 -1 1\nv -1 -1 1\nv -1 0.6 -1\nv 1 0.6 -1\nv 1 0.6 1\nv -1 0.6 1\nv 0 1.5 -1\nv 0 1.5 1\n" +
        "f 1 2 3 4\nf 1 2 6 5\nf 2 3 7 6\nf 3 4 8 7\nf 4 1 5 8\nf 5 6 9\nf 8 7 10\nf 6 7 10 9\nf 8 5 9 10\n";

    private static readonly ConditionalWeakTable<string, ObjData> ParseCache = new();
    private static readonly ConditionalWeakTable<ObjData, Dictionary<int, WireMesh>> MeshCache = new();

    public override string Id => "obj";

    public override string DisplayName => "3D-Modell (OBJ)";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("featureAngle", "Kanten-Filter", 0, 60, 1, Unit: "°"),
        .. ViewParams,
    ];

    public override IReadOnlyList<TextParamDescriptor> TextParams { get; } =
    [
        new(ObjKey, "OBJ-Inhalt", DefaultObj, TextParamKind.Data),
        new(SourceNameKey, "Quelle", "Beispiel", TextParamKind.Data),
    ];

    public static ObjData Parse(string obj) => ParseCache.GetValue(obj, ObjImporter.Parse);

    /// <summary>Obergrenze für Kanten: mehr kann ein Strahl ohnehin nicht flimmerfrei zeichnen.</summary>
    public const int MaxEdges = 10_000;

    public static WireMesh ToMesh(ObjData data, float featureAngleDegrees)
    {
        var edges = MeshEdges.Build(data.Vertices, data.Faces, data.Lines, featureAngleDegrees);
        if (edges.Count > MaxEdges)
        {
            edges.RemoveRange(MaxEdges, edges.Count - MaxEdges);
        }

        return new WireMesh(data.Vertices, edges).Normalized();
    }

    public override WireMesh GetMesh(ShapeDefinition shape)
    {
        var data = Parse(shape.GetText(ObjKey));
        var angle = shape.GetF("featureAngle");
        var key = (int)MathF.Round(angle * 100);
        var perData = MeshCache.GetOrCreateValue(data);
        lock (perData)
        {
            if (!perData.TryGetValue(key, out var mesh))
            {
                mesh = ToMesh(data, angle);
                perData[key] = mesh;
            }

            return mesh;
        }
    }
}

/// <summary>
/// Live-Teil einer 3D-Shape: Tabelle mit Raumpunkten (gleichmäßig in der Zeit, inkl. Sprüngen),
/// pro Sample gedreht und projiziert. Keine Allokation, keine Exceptions.
/// </summary>
public sealed class MeshPart : ScenePart
{
    public const int DefaultLutSize = 1 << 14;

    /// <summary>Aktualisierungen der Drehmatrix pro Sekunde.</summary>
    public const double RotationRate = 4000;

    private readonly Vector3[] _lut;
    private readonly MeshShapeTypeBase.View _view;
    private readonly Matrix3x2 _m;
    private readonly double _t0;
    private readonly double _t1;
    private readonly bool _spinning;
    private readonly Matrix4x4 _staticRotation;

    // Nur vom Audio-Thread benutzt: Drehmatrix wird je Zeitpunkt einmal berechnet.
    private double _cachedTime = double.NaN; // Index des Drehschritts
    private Matrix4x4 _cachedRotation;

    public MeshPart(Vector3[] lut, MeshShapeTypeBase.View view, Matrix3x2 transform, double traceStart, double traceEnd)
    {
        _lut = lut;
        _view = view;
        _m = transform;
        _t0 = Math.Clamp(traceStart, 0, 1);
        _t1 = Math.Max(_t0, Math.Clamp(traceEnd, 0, 1));
        _spinning = view.SpinDegPerSec != Vector3.Zero;
        _staticRotation = view.RotationAt(0);
    }

    public int Size => _lut.Length;

    public override void Sample(double u, ref readonly SampleContext context, out float x, out float y)
    {
        var n = _lut.Length;
        var f = (_t0 + ((_t1 - _t0) * u)) * n;
        var i = (int)f;
        if (i >= n)
        {
            i = n - 1;
        }
        else if (i < 0)
        {
            i = 0;
        }

        var frac = (float)(f - i);
        var p = Vector3.Lerp(_lut[i], _lut[i + 1 < n ? i + 1 : 0], frac);

        Matrix4x4 rot;
        if (!_spinning)
        {
            rot = _staticRotation;
        }
        else
        {
            // Drehung in 0,25-ms-Schritten (4 kHz): bei 720 °/s höchstens 0,18° je Schritt – unsichtbar,
            // spart aber die Matrix je Sample (Stimmen und Oversampling teilen sich denselben Schritt).
            var step = Math.Floor(context.Time * RotationRate);
            if (step != _cachedTime)
            {
                _cachedRotation = _view.RotationAt(step / RotationRate);
                _cachedTime = step;
            }

            rot = _cachedRotation;
        }

        var q = Project(Vector3.Transform(p, rot), _view.Size, _view.Perspective);
        x = (q.X * _m.M11) + (q.Y * _m.M21) + _m.M31;
        y = (q.X * _m.M12) + (q.Y * _m.M22) + _m.M32;
    }

    /// <summary>
    /// Zentralprojektion mit Kamera auf der +Z-Achse. Perspektive 0 = parallel, 1 = starke Verzerrung.
    /// Die Skalierung ist so gewählt, dass ein Punkt bei z = 0 immer gleich groß bleibt.
    /// </summary>
    public static Vector2 Project(Vector3 p, float size, float perspective)
    {
        var k = 1f;
        if (perspective > 1e-4f)
        {
            var distance = 1f + (3f / perspective);          // 4 (stark) … sehr weit (parallel)
            var denom = MathF.Max(distance - p.Z, 0.05f);
            k = distance / denom;
        }

        return new Vector2(p.X * k * size, p.Y * k * size);
    }

    /// <summary>
    /// Baut die Zeittabelle: Strecken bekommen Zeit ∝ Länge, Sprünge (auch vom letzten Zug zurück zum
    /// ersten) Länge / Blanking-Tempo. Abtastung gleichmäßig in der Zeit.
    /// </summary>
    public static Vector3[] BuildLut(IReadOnlyList<List<Vector3>> strokes, float blankingSpeed, int size)
    {
        var points = new List<Vector3>();
        var durations = new List<float>(); // Dauer des Segments VON points[i] nach points[i+1]
        var blank = MathF.Max(blankingSpeed, 0.1f);
        foreach (var s in strokes)
        {
            if (points.Count > 0)
            {
                durations.Add(Vector3.Distance(points[^1], s[0]) / blank);
            }

            points.Add(s[0]);
            for (var i = 1; i < s.Count; i++)
            {
                durations.Add(Vector3.Distance(s[i - 1], s[i]));
                points.Add(s[i]);
            }
        }

        durations.Add(Vector3.Distance(points[^1], points[0]) / blank); // zurück zum Anfang
        var total = durations.Sum();
        var lut = new Vector3[size];
        if (total <= 1e-9f)
        {
            Array.Fill(lut, points[0]);
            return lut;
        }

        var seg = 0;
        var segStart = 0f;
        for (var k = 0; k < size; k++)
        {
            var t = total * k / size;
            while (seg < durations.Count - 1 && t >= segStart + durations[seg])
            {
                segStart += durations[seg];
                seg++;
            }

            var a = points[seg];
            var b = points[(seg + 1) % points.Count];
            var d = durations[seg];
            lut[k] = d > 1e-12f ? Vector3.Lerp(a, b, Math.Clamp((t - segStart) / d, 0f, 1f)) : a;
        }

        return lut;
    }
}
