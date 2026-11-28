using System.Numerics;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Geometry;
using PhosphorForge.Core.Shapes;

namespace PhosphorForge.Tests.Core;

public class ShapeEngineTests
{
    public static TheoryData<string> AllTypes() => [.. ShapeRegistry.All.Select(t => t.Id)];

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void Every_shape_type_builds_finite_paths_within_bounds(string typeId)
    {
        var shape = ShapeRegistry.Create(typeId);
        var set = shape.Type.Build(shape);
        set.IsEmpty.Should().BeFalse();
        foreach (var p in set.Paths.SelectMany(p => p.Points))
        {
            float.IsFinite(p.X).Should().BeTrue();
            float.IsFinite(p.Y).Should().BeTrue();
            p.Length().Should().BeLessThanOrEqualTo(1.6f);
        }
    }

    [Theory]
    [InlineData("circle")]
    [InlineData("ellipse")]
    [InlineData("rectangle")]
    [InlineData("polygon")]
    [InlineData("star")]
    [InlineData("heart")]
    [InlineData("infinity")]
    [InlineData("lissajous")]
    [InlineData("rose")]
    [InlineData("hypotrochoid")]
    [InlineData("epitrochoid")]
    public void Closed_shapes_are_closed(string typeId)
    {
        var shape = ShapeRegistry.Create(typeId);
        var path = shape.Type.Build(shape).Paths.Single();
        if (path.Closed)
        {
            return;
        }

        Vector2.Distance(path.Points[0], path.Points[^1]).Should().BeLessThan(1e-3f);
    }

    [Fact]
    public void Circle_length_is_two_pi_r()
    {
        var shape = ShapeRegistry.Create("circle");
        shape.Set("radius", 0.5);
        shape.Type.Build(shape).TotalLength.Should().BeApproximately(MathF.PI, 1e-3f);
    }

    [Fact]
    public void Rectangle_length_is_its_perimeter()
    {
        var shape = ShapeRegistry.Create("rectangle");
        shape.Set("width", 1.0);
        shape.Set("height", 0.5);
        shape.Type.Build(shape).TotalLength.Should().BeApproximately(3f, 1e-5f);
    }

    [Fact]
    public void Params_are_clamped_and_integers_rounded()
    {
        var shape = ShapeRegistry.Create("polygon");
        shape.Set("sides", 2.6);
        shape.Get("sides").Should().Be(3);
        shape.Set("sides", 1000);
        shape.Get("sides").Should().Be(32);
        shape.Set("radius", double.NaN);
        shape.Get("radius").Should().Be(0.9);
    }

    [Fact]
    public void Transform_applies_scale_rotation_then_position()
    {
        var shape = ShapeRegistry.Create("line");
        shape.Set(CommonParams.ScaleX, 2);
        shape.Set(CommonParams.Rotation, 90);
        shape.Set(CommonParams.PosX, 0.5);
        var p = Vector2.Transform(new Vector2(0.25f, 0), shape.GetTransform());
        p.X.Should().BeApproximately(0.5f, 1e-5f);
        p.Y.Should().BeApproximately(0.5f, 1e-5f);
    }

    [Fact]
    public void Lut_has_constant_beam_speed_on_drawn_parts()
    {
        // Rechteck: Strahl muss trotz Ecken gleichmäßig schnell laufen (Bogenlängen-Abtastung).
        var rect = new Polyline([new(-1, -1), new(1, -1), new(1, 1), new(-1, 1)], closed: true);
        var lut = PathTimeline.BuildLut([rect], new TimelineOptions(), 800);
        var steps = Enumerable.Range(0, lut.Length).Select(i => Vector2.Distance(lut[i], lut[(i + 1) % lut.Length])).ToArray();
        steps.Max().Should().BeApproximately(8f / 800, 1e-4f);
        steps.Min().Should().BeGreaterThan(8f / 800 * 0.7f); // an Ecken wird die Diagonale abgekürzt
    }

    [Fact]
    public void Jumps_are_faster_than_drawing()
    {
        var a = new Polyline([new(-1, 0), new(-0.5f, 0)]);
        var b = new Polyline([new(0.5f, 0), new(1, 0)]);
        var segs = PathTimeline.BuildSegments([a, b], new TimelineOptions { BlankingSpeed = 5 }, null);
        // Zeichnen: 0.5 + 0.5, Sprünge: 1.0/5 hin + 2.0/5 zurück
        segs.Sum(s => s.Duration).Should().BeApproximately(1.0 + 0.2 + 0.4, 1e-5);
    }

    [Fact]
    public void Corner_dwell_adds_time_only_at_sharp_corners()
    {
        var square = new Polyline([new(0, 0), new(1, 0), new(1, 1), new(0, 1)], closed: true);
        var circle = Curves.Parametric(t => new Vector2(MathF.Cos((float)t), MathF.Sin((float)t)), 0, Math.Tau, 256, true);
        var opts = new TimelineOptions { CornerDwell = 1, BlankingSpeed = 1 };

        var sq = PathTimeline.BuildSegments([square], opts, null);
        sq.Count(s => s.A == s.B && s.Duration > 0).Should().Be(4);

        var ci = PathTimeline.BuildSegments([circle], opts, null);
        ci.Count(s => s.A == s.B && s.Duration > 0).Should().Be(0);
    }

    [Fact]
    public void Trim_keeps_requested_fraction_of_length()
    {
        var line = new Polyline([new(0, 0), new(1, 0), new(2, 0), new(3, 0), new(4, 0)]);
        var trimmed = PathTimeline.Trim([line], 0.25f, 0.75f);
        trimmed.Sum(p => p.Length).Should().BeApproximately(2f, 1e-5f);
        trimmed[0].Start.X.Should().BeApproximately(1f, 1e-5f);
        PathTimeline.Trim([line], 0.6f, 0.4f).Should().BeEmpty();
    }

    [Fact]
    public void Path_optimizer_reduces_jump_length_and_keeps_all_paths()
    {
        // Kurze Striche in zufälliger Reihenfolge entlang einer Linie.
        var rng = new Random(42);
        var paths = Enumerable.Range(0, 40)
            .Select(i => new Polyline([new(i * 0.05f, 0), new((i * 0.05f) + 0.02f, 0)]))
            .OrderBy(_ => rng.Next())
            .ToList();
        var before = PathOptimizer.JumpLength(paths);
        var optimized = PathOptimizer.Optimize(paths);
        optimized.Should().HaveCount(40);
        optimized.Sum(p => p.Length).Should().BeApproximately(paths.Sum(p => p.Length), 1e-4f);
        var after = PathOptimizer.JumpLength(optimized);
        after.Should().BeLessThan(before * 0.2f);
        // Optimum: Lücken 0.03 · 39 + Rücksprung ≈ 1.95 → insgesamt ≈ 3.1
        after.Should().BeLessThan(3.3f);
    }

    [Fact]
    public void Path_optimizer_reverses_open_paths_when_that_is_shorter()
    {
        var a = new Polyline([new(0, 0), new(1, 0)]);
        var b = new Polyline([new(2, 0), new(1.1f, 0)]); // falsch herum
        var c = new Polyline([new(2.1f, 0), new(3, 0)]);
        PathOptimizer.JumpLength([a, b, c]).Should().BeApproximately(5f, 1e-4f);
        PathOptimizer.JumpLength(PathOptimizer.Optimize([a, b, c])).Should().BeApproximately(3.2f, 1e-4f);
    }

    [Fact]
    public void Scene_weights_split_the_cycle()
    {
        var scene = new Scene();
        var left = ShapeRegistry.Create("circle");
        left.Set("radius", 0.2);
        left.Set(CommonParams.PosX, -0.5);
        left.Set(CommonParams.Weight, 3);
        var right = ShapeRegistry.Create("circle");
        right.Set("radius", 0.2);
        right.Set(CommonParams.PosX, 0.5);
        scene.Shapes.AddRange([left, right]);
        scene.Render.BlankingSpeed = 1000; // Sprünge praktisch zeitlos, damit nur die Gewichtung zählt

        var compiled = SceneCompiler.Compile(scene).Scene;
        var ctx = default(SampleContext);
        var leftCount = 0;
        for (var i = 0; i < 1000; i++)
        {
            compiled.Sample(i / 1000.0, ref ctx, out var x, out _);
            if (x < 0)
            {
                leftCount++;
            }
        }

        leftCount.Should().BeInRange(730, 770);
    }

    [Fact]
    public void Static_formula_shape_is_precomputed_and_dynamic_one_is_live()
    {
        var scene = new Scene();
        var f = ShapeRegistry.Create("formula");
        f.SetText("x", "0.5 * cos(tau * t)");
        f.SetText("y", "0.5 * sin(tau * t)");
        scene.Shapes.Add(f);
        var compiled = (CompiledShapeScene)SceneCompiler.Compile(scene).Scene;
        compiled.PartCount.Should().Be(1);

        f.SetText("x", "0.5 * cos(tau * t) + time");
        var dynamicScene = SceneCompiler.Compile(scene).Scene;
        var ctx = new SampleContext { Time = 0.25 };
        dynamicScene.Sample(0, ref ctx, out var x, out _);
        x.Should().BeApproximately(0.75f, 1e-5f);
    }

    [Fact]
    public void Formula_errors_are_reported_and_do_not_break_other_shapes()
    {
        var scene = new Scene();
        var bad = ShapeRegistry.Create("formula");
        bad.SetText("x", "sin(t");
        scene.Shapes.Add(bad);
        scene.Shapes.Add(ShapeRegistry.Create("circle"));

        var result = SceneCompiler.Compile(scene);
        result.Diagnostics.Should().ContainSingle(d => d.ShapeId == bad.Id && d.TextKey == "x");
        result.Scene.Should().BeOfType<CompiledShapeScene>();
    }

    [Fact]
    public void Disabled_and_empty_scenes_compile_to_silence()
    {
        var scene = new Scene();
        var c = ShapeRegistry.Create("circle");
        c.Enabled = false;
        scene.Shapes.Add(c);
        SceneCompiler.Compile(scene).Scene.Should().BeSameAs(EmptyScene.Instance);
    }

    [Fact]
    public void Text_with_many_subpaths_jumps_between_shapes_inside_the_cycle()
    {
        // Zwei Shapes: Ende der ersten springt zum Start der zweiten (kein Sprung am Phasenwechsel).
        var scene = new Scene();
        var a = ShapeRegistry.Create("line");
        a.Set("x1", -0.9); a.Set("x2", -0.1); a.Set("y1", 0); a.Set("y2", 0);
        var b = ShapeRegistry.Create("line");
        b.Set("x1", 0.1); b.Set("x2", 0.9); b.Set("y1", 0); b.Set("y2", 0);
        scene.Shapes.AddRange([a, b]);
        var compiled = SceneCompiler.Compile(scene).Scene;
        var ctx = default(SampleContext);
        compiled.Sample(0.4999, ref ctx, out var xEnd, out _);
        compiled.Sample(0.5, ref ctx, out var xStart, out _);
        Math.Abs(xEnd - xStart).Should().BeLessThan(0.05f);
    }
}
