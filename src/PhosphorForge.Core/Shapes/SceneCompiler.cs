using System.Numerics;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Formulas;
using PhosphorForge.Core.Geometry;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Core.Shapes;

/// <summary>Meldung zu einer Shape beim Kompilieren (z. B. Formelfehler).</summary>
public sealed record ShapeDiagnostic(Guid ShapeId, string Message, string? TextKey = null, int? Position = null);

/// <summary>Ergebnis des Szenen-Compilers.</summary>
public sealed record SceneCompileResult(CompiledScene Scene, IReadOnlyList<ShapeDiagnostic> Diagnostics)
{
    /// <summary>Shape-Id je kompiliertem Abschnitt (Index = Abschnitt, für Live-Modulation).</summary>
    public IReadOnlyList<Guid> PartShapeIds { get; init; } = [];
}

/// <summary>
/// Übersetzt eine <see cref="Scene"/> in eine <see cref="CompiledScene"/> für den Audio-Thread.
/// Statische Shapes werden komplett vorberechnet (Transform, Pfad-Optimierung, Zuschnitt, Zeitachse,
/// Abtasttabelle). Formel-Shapes mit zeitabhängigen Variablen werden live pro Sample ausgewertet.
/// Läuft außerhalb des Audio-Threads und darf allokieren.
/// </summary>
public static class SceneCompiler
{
    public static SceneCompileResult Compile(Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var diagnostics = new List<ShapeDiagnostic>();
        var settings = scene.Render;
        var lutSize = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Clamp(settings.LutSize, 256, 1 << 16));

        // 1. Jede aktive Shape vorbereiten.
        var prepared = new List<Prepared>();
        foreach (var shape in scene.Shapes)
        {
            if (!shape.Enabled || !ShapeRegistry.TryGet(shape.TypeId, out var type))
            {
                continue;
            }

            try
            {
                var p = Prepare(shape, type, settings, diagnostics);
                p = p is null ? null : p with
                {
                    ShapeId = shape.Id,
                    Pivot = new Vector2(shape.GetF(CommonParams.PosX), shape.GetF(CommonParams.PosY)),
                    Effects = Effects.EffectChain.Create(shape.Effects, 0, master: false),
                };
                if (p is not null)
                {
                    prepared.Add(p);
                }
            }
            catch (Exception ex)
            {
                // Eine fehlerhafte Shape darf nie die ganze Szene (oder die App) zerstören.
                diagnostics.Add(new ShapeDiagnostic(shape.Id, L.F("Shape konnte nicht erzeugt werden: {0}", ex.Message)));
            }
        }

        if (prepared.Count == 0)
        {
            return new SceneCompileResult(EmptyScene.Instance, diagnostics);
        }

        // 2. Zeitachsen bauen; jede statische Shape springt am Ende zum Start der nächsten.
        var parts = new ScenePart[prepared.Count];
        var ends = new double[prepared.Count];
        var totalWeight = prepared.Sum(p => p.Weight);
        double acc = 0;
        for (var i = 0; i < prepared.Count; i++)
        {
            var p = prepared[i];
            var next = prepared[(i + 1) % prepared.Count];
            parts[i] = p.Paths is not null
                ? new LutPart(PathTimeline.BuildLut(p.Paths, p.Timeline, lutSize, next.StartPoint))
                : p.Dynamic!;
            acc += p.Weight / totalWeight;
            ends[i] = acc;
        }

        ends[^1] = 1.0;
        var pivots = prepared.Select(p => p.Pivot).ToArray();
        var chains = prepared.Select(p => p.Effects).ToArray();
        return new SceneCompileResult(new CompiledShapeScene(parts, ends, pivots, chains), diagnostics)
        {
            PartShapeIds = prepared.Select(p => p.ShapeId).ToArray(),
        };
    }

    private static Prepared? Prepare(ShapeDefinition shape, ShapeType type, SceneRenderSettings settings, List<ShapeDiagnostic> diagnostics)
    {
        var timeline = new TimelineOptions
        {
            BlankingSpeed = (float)settings.BlankingSpeed,
            CornerDwell = (float)settings.CornerDwell,
        };
        var traceStart = shape.GetF(CommonParams.TraceStart);
        var traceEnd = shape.GetF(CommonParams.TraceEnd);
        var weight = shape.Get(CommonParams.Weight);
        var transform = shape.GetTransform();

        var live = type.CreateLivePart(shape, timeline, transform);
        if (live is not null)
        {
            var ctx0 = default(SampleContext);
            live.Sample(0, ref ctx0, out var sx, out var sy);
            return new Prepared(null, live, timeline, weight, new Vector2(sx, sy));
        }

        if (type is FormulaShapeType)
        {
            var (fx, fy) = FormulaShapeType.CompileFormulas(shape);
            if (!fx.Success)
            {
                diagnostics.Add(new ShapeDiagnostic(shape.Id, fx.Error!, FormulaShapeType.XKey, fx.ErrorPosition));
            }

            if (!fy.Success)
            {
                diagnostics.Add(new ShapeDiagnostic(shape.Id, fy.Error!, FormulaShapeType.YKey, fy.ErrorPosition));
            }

            if (!fx.Success || !fy.Success)
            {
                return null;
            }

            if (fx.Formula!.IsTimeVarying || fy.Formula!.IsTimeVarying)
            {
                var dyn = new FormulaPart(fx.Formula, fy.Formula!, transform, traceStart, traceEnd);
                return new Prepared(null, dyn, timeline, weight, dyn.PointAt(0));
            }
        }

        var set = type.Build(shape);
        if (set.IsEmpty)
        {
            return null;
        }

        var paths = set.Transformed(transform).Paths;
        if (settings.OptimizePaths && paths.Count > 1)
        {
            paths = PathOptimizer.Optimize(paths);
        }

        paths = PathTimeline.Trim(paths, traceStart, traceEnd);
        if (paths.Count == 0)
        {
            return null;
        }

        return new Prepared(paths, null, timeline, weight, paths[0].Start);
    }

    private sealed record Prepared(List<Polyline>? Paths, ScenePart? Dynamic, TimelineOptions Timeline, double Weight, Vector2 StartPoint)
    {
        public Guid ShapeId { get; init; }

        public Vector2 Pivot { get; init; }

        public Effects.EffectChain Effects { get; init; } = Core.Effects.EffectChain.Empty;
    }
}

/// <summary>Ein Abschnitt des Bildzyklus (eine Shape).</summary>
public abstract class ScenePart
{
    public abstract void Sample(double u, ref readonly SampleContext context, out float x, out float y);
}

/// <summary>Vorberechnete Shape: gleichmäßig in der Zeit abgetastete Tabelle, linear interpoliert.</summary>
public sealed class LutPart(Vector2[] lut) : ScenePart
{
    private readonly Vector2[] _lut = lut;

    public int Size => _lut.Length;

    public override void Sample(double u, ref readonly SampleContext context, out float x, out float y)
    {
        var n = _lut.Length;
        var f = u * n;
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
        var a = _lut[i];
        var b = _lut[i + 1 < n ? i + 1 : 0];
        x = a.X + ((b.X - a.X) * frac);
        y = a.Y + ((b.Y - a.Y) * frac);
    }
}

/// <summary>Formel-Shape, die live pro Sample berechnet wird (zeitabhängige Variablen).</summary>
public sealed class FormulaPart : ScenePart
{
    private readonly Func<double[], double> _fx;
    private readonly Func<double[], double> _fy;
    private readonly Matrix3x2 _m;
    private readonly double _t0;
    private readonly double _t1;
    private readonly double[] _vars = new double[FormulaVariables.Count]; // nur vom Audio-Thread benutzt

    public FormulaPart(CompiledFormula fx, CompiledFormula fy, Matrix3x2 transform, double traceStart, double traceEnd)
    {
        _fx = fx.Evaluate;
        _fy = fy.Evaluate;
        _m = transform;
        _t0 = Math.Clamp(traceStart, 0, 1);
        _t1 = Math.Max(_t0, Math.Clamp(traceEnd, 0, 1));
    }

    /// <summary>Punkt bei t (Zeit 0) – für Sprungziele beim Kompilieren.</summary>
    internal Vector2 PointAt(double t)
    {
        var ctx = default(SampleContext);
        Sample(t, ref ctx, out var x, out var y);
        return new Vector2(x, y);
    }

    public override void Sample(double u, ref readonly SampleContext c, out float x, out float y)
    {
        var v = _vars;
        v[FormulaVariables.T] = _t0 + ((_t1 - _t0) * u);
        v[FormulaVariables.Time] = c.Time;
        v[FormulaVariables.Freq] = c.Freq;
        v[FormulaVariables.Note] = c.Note;
        v[FormulaVariables.Velocity] = c.Velocity;
        v[FormulaVariables.Env] = c.Env;
        v[FormulaVariables.Clock] = c.Clock;
        for (var i = 0; i < 4; i++)
        {
            v[FormulaVariables.Lfo1 + i] = c.Lfo[i];
        }

        for (var i = 0; i < 8; i++)
        {
            v[FormulaVariables.Macro1 + i] = c.Macro[i];
        }

        var fx = _fx(v);
        var fy = _fy(v);
        var px = (float)(double.IsFinite(fx) ? fx : 0);
        var py = (float)(double.IsFinite(fy) ? fy : 0);
        x = (px * _m.M11) + (py * _m.M21) + _m.M31;
        y = (px * _m.M12) + (py * _m.M22) + _m.M32;
    }
}

/// <summary>Kompilierte Szene: Abschnitte nach Gewichtung auf den Bildzyklus verteilt.</summary>
public sealed class CompiledShapeScene : CompiledScene
{
    private readonly ScenePart[] _parts;
    private readonly double[] _ends;
    private readonly Vector2[] _pivots;
    private readonly Effects.EffectChain[] _chains;

    public CompiledShapeScene(ScenePart[] parts, double[] ends, Vector2[]? pivots = null, Effects.EffectChain[]? chains = null)
    {
        _pivots = pivots ?? new Vector2[parts.Length];
        _chains = chains ?? Enumerable.Repeat(Effects.EffectChain.Empty, parts.Length).ToArray();
        if (parts.Length == 0 || parts.Length != ends.Length)
        {
            throw new ArgumentException("Abschnitte und Grenzen passen nicht zusammen.");
        }

        _parts = parts;
        _ends = ends;
    }

    public int PartCount => _parts.Length;

    public override void Sample(double phase, ref readonly SampleContext context, out float x, out float y)
    {
        // Wenige Shapes: lineare Suche ist schneller als Binärsuche.
        var i = 0;
        var last = _parts.Length - 1;
        while (i < last && phase >= _ends[i])
        {
            i++;
        }

        var start = i == 0 ? 0 : _ends[i - 1];
        var span = _ends[i] - start;
        var u = span > 0 ? (phase - start) / span : 0;
        var chain = _chains[i];
        if (chain.IsEmpty)
        {
            _parts[i].Sample(u, in context, out x, out y);
        }
        else
        {
            // Effekte arbeiten relativ zum Shape-Mittelpunkt (Drehen, Kaleidoskop … um die eigene Mitte).
            var uu = chain.RemapPhase(u, out var copy);
            _parts[i].Sample(uu, in context, out x, out y);
            var pv = _pivots[i];
            x -= pv.X;
            y -= pv.Y;
            chain.Process(ref x, ref y, copy, in context);
            x += pv.X;
            y += pv.Y;
        }

        // Live-Modulation des Shape-Transforms: um den Shape-Mittelpunkt drehen/skalieren, dann verschieben.
        var mods = context.ShapeMods;
        if (context.HasShapeMods && mods is not null)
        {
            const int n = 5; // ShapeLiveParam-Anzahl
            var b = i * n;
            if (b + n <= mods.Length)
            {
                var dx = mods[b];
                var dy = mods[b + 1];
                var rot = mods[b + 2];
                var sx = mods[b + 3];
                var sy = mods[b + 4];
                if (rot != 0 || sx != 0 || sy != 0)
                {
                    var pv = _pivots[i];
                    var px = (x - pv.X) * (float)(1 + sx);
                    var py = (y - pv.Y) * (float)(1 + sy);
                    var a = rot * (Math.PI / 180);
                    Dsp.FastMath.SinCos(a, out var sa, out var ca);
                    var c = (float)ca;
                    var s = (float)sa;
                    x = pv.X + ((px * c) - (py * s));
                    y = pv.Y + ((px * s) + (py * c));
                }

                x += (float)dx;
                y += (float)dy;
            }
        }
    }
}
