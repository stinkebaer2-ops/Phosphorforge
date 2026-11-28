using System.Numerics;
using PhosphorForge.Core.Geometry;

namespace PhosphorForge.Core.Shapes;

/// <summary>Die eingebauten geometrischen Grundformen.</summary>
public static class Primitives
{
    public static IReadOnlyList<ShapeType> All { get; } =
    [
        new CircleType(), new EllipseType(), new LineType(), new RectangleType(), new PolygonType(),
        new StarType(), new SpiralType(), new HeartType(), new InfinityType(), new LissajousType(),
        new RoseType(), new HypotrochoidType(), new EpitrochoidType(),
    ];

    internal static Vector2 V(double x, double y) => new((float)x, (float)y);

    internal static int Gcd(int a, int b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }

        return Math.Max(a, 1);
    }

    /// <summary>Skaliert einen Pfad so, dass er in den Radius <paramref name="radius"/> passt.</summary>
    internal static Polyline FitRadius(Polyline p, float radius)
    {
        var max = p.Points.Count == 0 ? 0 : p.Points.Max(v => v.Length());
        if (max < 1e-9f)
        {
            return p;
        }

        var s = radius / max;
        return new Polyline(p.Points.Select(v => v * s), p.Closed);
    }
}

public sealed class CircleType : ShapeType
{
    public override string Id => "circle";

    public override string DisplayName => "Kreis";

    public override IReadOnlyList<ParamDescriptor> Params { get; } = [new("radius", "Radius", 0, 1.5, 0.9)];

    public override PathSet Build(ShapeDefinition s)
    {
        var r = s.Get("radius");
        return PathSet.Single(Curves.Parametric(t => Primitives.V(r * Math.Cos(t), r * Math.Sin(t)), 0, Math.Tau, 512, closed: true));
    }
}

public sealed class EllipseType : ShapeType
{
    public override string Id => "ellipse";

    public override string DisplayName => "Ellipse";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
        [new("radiusX", "Radius X", 0, 1.5, 0.9), new("radiusY", "Radius Y", 0, 1.5, 0.5)];

    public override PathSet Build(ShapeDefinition s)
    {
        var rx = s.Get("radiusX");
        var ry = s.Get("radiusY");
        return PathSet.Single(Curves.Parametric(t => Primitives.V(rx * Math.Cos(t), ry * Math.Sin(t)), 0, Math.Tau, 512, closed: true));
    }
}

public sealed class LineType : ShapeType
{
    public override string Id => "line";

    public override string DisplayName => "Linie";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("x1", "Start X", -1.5, 1.5, -0.8), new("y1", "Start Y", -1.5, 1.5, 0),
        new("x2", "Ende X", -1.5, 1.5, 0.8), new("y2", "Ende Y", -1.5, 1.5, 0),
    ];

    public override PathSet Build(ShapeDefinition s) =>
        // Hin und zurück zeichnen: kein Sprung, gleichmäßig hell.
        PathSet.Single(new Polyline([Primitives.V(s.Get("x1"), s.Get("y1")), Primitives.V(s.Get("x2"), s.Get("y2")), Primitives.V(s.Get("x1"), s.Get("y1"))], closed: false));
}

public sealed class RectangleType : ShapeType
{
    public override string Id => "rectangle";

    public override string DisplayName => "Rechteck";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
        [new("width", "Breite", 0, 3, 1.6), new("height", "Höhe", 0, 3, 1.2)];

    public override PathSet Build(ShapeDefinition s)
    {
        var w = s.Get("width") / 2;
        var h = s.Get("height") / 2;
        return PathSet.Single(new Polyline([Primitives.V(-w, -h), Primitives.V(w, -h), Primitives.V(w, h), Primitives.V(-w, h)], closed: true));
    }
}

public sealed class PolygonType : ShapeType
{
    public override string Id => "polygon";

    public override string DisplayName => "Vieleck";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
        [new("sides", "Ecken", 3, 32, 6, IsInteger: true), new("radius", "Radius", 0, 1.5, 0.9)];

    public override PathSet Build(ShapeDefinition s)
    {
        var n = s.GetI("sides");
        var r = s.Get("radius");
        var start = (Math.PI / 2) - (Math.PI / n); // flache Unterkante
        var pts = Enumerable.Range(0, n).Select(i => Primitives.V(r * Math.Cos(start + (i * Math.Tau / n)), r * Math.Sin(start + (i * Math.Tau / n))));
        return PathSet.Single(new Polyline(pts, closed: true));
    }
}

public sealed class StarType : ShapeType
{
    public override string Id => "star";

    public override string DisplayName => "Stern";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("points", "Zacken", 3, 24, 5, IsInteger: true),
        new("inner", "Innenradius", 0.05, 0.95, 0.45),
        new("radius", "Radius", 0, 1.5, 0.9),
    ];

    public override PathSet Build(ShapeDefinition s)
    {
        var n = s.GetI("points");
        var r = s.Get("radius");
        var ri = r * s.Get("inner");
        var pts = new List<Vector2>(2 * n);
        for (var i = 0; i < 2 * n; i++)
        {
            var a = (Math.PI / 2) + (i * Math.PI / n);
            var rr = i % 2 == 0 ? r : ri;
            pts.Add(Primitives.V(rr * Math.Cos(a), rr * Math.Sin(a)));
        }

        return PathSet.Single(new Polyline(pts, closed: true));
    }
}

public sealed class SpiralType : ShapeType
{
    public override string Id => "spiral";

    public override string DisplayName => "Spirale";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("turns", "Windungen", 0.5, 30, 5),
        new("inner", "Innenradius", 0, 0.9, 0.05),
        new("radius", "Radius", 0, 1.5, 0.9),
        ParamDescriptor.Choice("pingpong", "Hin und zurück", ["Nein", "Ja"], 1),
    ];

    public override PathSet Build(ShapeDefinition s)
    {
        var turns = s.Get("turns");
        var r0 = s.Get("radius") * s.Get("inner");
        var r1 = s.Get("radius");
        var seg = (int)Math.Clamp(turns * 128, 64, 8192);
        var outward = Curves.Parametric(
            u => Primitives.V((r0 + ((r1 - r0) * u)) * Math.Cos(u * turns * Math.Tau), (r0 + ((r1 - r0) * u)) * Math.Sin(u * turns * Math.Tau)),
            0, 1, seg, closed: false);
        if (s.GetI("pingpong") == 0)
        {
            return PathSet.Single(outward);
        }

        // Zurück in Gegenrichtung (um eine halbe Windung versetzt) – vermeidet den Sprung von außen zur Mitte.
        var back = Curves.Parametric(
            u => Primitives.V((r0 + ((r1 - r0) * u)) * Math.Cos((u * turns * Math.Tau) + Math.PI), (r0 + ((r1 - r0) * u)) * Math.Sin((u * turns * Math.Tau) + Math.PI)),
            1, 0, seg, closed: false);
        return PathSet.Single(new Polyline(outward.Points.Concat(back.Points), closed: false));
    }
}

public sealed class HeartType : ShapeType
{
    public override string Id => "heart";

    public override string DisplayName => "Herz";

    public override IReadOnlyList<ParamDescriptor> Params { get; } = [new("radius", "Größe", 0, 1.5, 0.9)];

    public override PathSet Build(ShapeDefinition s)
    {
        var p = Curves.Parametric(
            t => Primitives.V(16 * Math.Pow(Math.Sin(t), 3), (13 * Math.Cos(t)) - (5 * Math.Cos(2 * t)) - (2 * Math.Cos(3 * t)) - Math.Cos(4 * t) + 2.5),
            0, Math.Tau, 512, closed: true);
        return PathSet.Single(Primitives.FitRadius(p, s.GetF("radius")));
    }
}

public sealed class InfinityType : ShapeType
{
    public override string Id => "infinity";

    public override string DisplayName => "Unendlich";

    public override IReadOnlyList<ParamDescriptor> Params { get; } = [new("radius", "Größe", 0, 1.5, 0.9)];

    public override PathSet Build(ShapeDefinition s)
    {
        var r = s.Get("radius");
        // Lemniskate von Bernoulli
        return PathSet.Single(Curves.Parametric(
            t =>
            {
                var d = 1 + (Math.Sin(t) * Math.Sin(t));
                return Primitives.V(r * Math.Cos(t) / d, r * Math.Sin(t) * Math.Cos(t) / d);
            },
            0, Math.Tau, 512, closed: true));
    }
}

public sealed class LissajousType : ShapeType
{
    public override string Id => "lissajous";

    public override string DisplayName => "Lissajous";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("a", "Frequenz X", 1, 16, 3, IsInteger: true),
        new("b", "Frequenz Y", 1, 16, 2, IsInteger: true),
        new("phase", "Phase", 0, 360, 90, Unit: "°"),
        new("radius", "Radius", 0, 1.5, 0.9),
    ];

    public override PathSet Build(ShapeDefinition s)
    {
        var a = s.GetI("a");
        var b = s.GetI("b");
        var ph = s.Get("phase") * Math.PI / 180;
        var r = s.Get("radius");
        var seg = 256 * Math.Max(a, b);
        return PathSet.Single(Curves.Parametric(t => Primitives.V(r * Math.Sin((a * t) + ph), r * Math.Sin(b * t)), 0, Math.Tau, seg, closed: true));
    }
}

public sealed class RoseType : ShapeType
{
    public override string Id => "rose";

    public override string DisplayName => "Rosenkurve";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("n", "Zähler n", 1, 12, 5, IsInteger: true),
        new("d", "Nenner d", 1, 12, 1, IsInteger: true),
        new("radius", "Radius", 0, 1.5, 0.9),
    ];

    public override PathSet Build(ShapeDefinition s)
    {
        var n = s.GetI("n");
        var d = s.GetI("d");
        var g = Primitives.Gcd(n, d);
        n /= g;
        d /= g;
        var k = (double)n / d;
        var period = (n * d) % 2 == 1 ? Math.PI * d : Math.Tau * d;
        var r = s.Get("radius");
        var seg = (int)Math.Clamp(256 * period / Math.PI, 256, 8192);
        return PathSet.Single(Curves.Parametric(
            t => Primitives.V(r * Math.Cos(k * t) * Math.Cos(t), r * Math.Cos(k * t) * Math.Sin(t)),
            0, period, seg, closed: true));
    }
}

public sealed class HypotrochoidType : ShapeType
{
    public override string Id => "hypotrochoid";

    public override string DisplayName => "Spirograph (innen)";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("R", "Großer Ring", 2, 24, 7, IsInteger: true),
        new("r", "Kleines Rad", 1, 23, 3, IsInteger: true),
        new("d", "Stiftabstand", 0, 3, 1.2),
        new("radius", "Größe", 0, 1.5, 0.9),
    ];

    public override PathSet Build(ShapeDefinition s) => Spiro(s, inside: true);

    internal static PathSet Spiro(ShapeDefinition s, bool inside)
    {
        double bigR = s.GetI("R");
        double r = Math.Min(s.GetI("r"), inside ? s.GetI("R") - 1 : 99);
        var d = s.Get("d") * r;
        var period = Math.Tau * r / Primitives.Gcd((int)bigR, (int)r);
        var seg = (int)Math.Clamp(period * 96, 512, 16384);
        Polyline p = inside
            ? Curves.Parametric(t => Primitives.V(((bigR - r) * Math.Cos(t)) + (d * Math.Cos((bigR - r) / r * t)), ((bigR - r) * Math.Sin(t)) - (d * Math.Sin((bigR - r) / r * t))), 0, period, seg, closed: true)
            : Curves.Parametric(t => Primitives.V(((bigR + r) * Math.Cos(t)) - (d * Math.Cos((bigR + r) / r * t)), ((bigR + r) * Math.Sin(t)) - (d * Math.Sin((bigR + r) / r * t))), 0, period, seg, closed: true);
        return PathSet.Single(Primitives.FitRadius(p, s.GetF("radius")));
    }
}

public sealed class EpitrochoidType : ShapeType
{
    public override string Id => "epitrochoid";

    public override string DisplayName => "Spirograph (außen)";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("R", "Großer Ring", 1, 24, 5, IsInteger: true),
        new("r", "Kleines Rad", 1, 24, 3, IsInteger: true),
        new("d", "Stiftabstand", 0, 3, 1),
        new("radius", "Größe", 0, 1.5, 0.9),
    ];

    public override PathSet Build(ShapeDefinition s) => HypotrochoidType.Spiro(s, inside: false);
}
