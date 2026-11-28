using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Modulation;
using PhosphorForge.Core.Shapes;

namespace PhosphorForge.Tests.Core;

public class ModulationTests
{
    [Theory]
    [InlineData(LfoShape.Sine)]
    [InlineData(LfoShape.Triangle)]
    [InlineData(LfoShape.SawUp)]
    [InlineData(LfoShape.SawDown)]
    [InlineData(LfoShape.Square)]
    [InlineData(LfoShape.SampleHold)]
    [InlineData(LfoShape.SmoothRandom)]
    public void Lfo_stays_in_range_and_moves(LfoShape shape)
    {
        var lfo = Lfo.Create(5, shape);
        var min = double.MaxValue;
        var max = double.MinValue;
        for (var i = 0; i < 48000; i++)
        {
            var v = lfo.Next(1.0 / 48000);
            min = Math.Min(min, v);
            max = Math.Max(max, v);
        }

        min.Should().BeGreaterThanOrEqualTo(-1);
        max.Should().BeLessThanOrEqualTo(1);
        (max - min).Should().BeGreaterThan(0.3);

        var uni = Lfo.Create(5, shape, bipolar: false);
        for (var i = 0; i < 48000; i++)
        {
            uni.Next(1.0 / 48000).Should().BeInRange(0, 1);
        }
    }

    [Fact]
    public void Sine_lfo_has_the_requested_rate()
    {
        var lfo = Lfo.Create(2);
        var crossings = 0;
        var prev = lfo.Next(0);
        for (var i = 0; i < 48000; i++)
        {
            var v = lfo.Next(1.0 / 48000);
            if (prev < 0 && v >= 0)
            {
                crossings++;
            }

            prev = v;
        }

        crossings.Should().Be(2);
    }

    [Fact]
    public void Matrix_sums_routes_and_scales_by_target_range()
    {
        var m = new ModulationState();
        m.SetMacro(0, 0.5);
        m.SetMacro(1, 1);
        m.SetRoutes(new ModRouteTable(
        [
            new ModRoute(ModSource.Macro1, ModTargetKind.Engine, (int)EngineModTarget.Pitch, 1),
            new ModRoute(ModSource.Macro2, ModTargetKind.Engine, (int)EngineModTarget.Pitch, -0.25),
            new ModRoute(ModSource.Macro2, ModTargetKind.ShapeLive, (1 * 5) + (int)ShapeLiveParam.Rotation, 0.5),
        ]));
        m.Tick(1.0 / 48000, 0, 0, 60, 0);
        m.EngineMods[(int)EngineModTarget.Pitch].Should().BeApproximately((0.5 * 24) - (0.25 * 24), 1e-9);
        m.ShapeMods[5 + 2].Should().BeApproximately(90, 1e-9);
        m.HasShapeMods.Should().BeTrue();

        m.SetRoutes(ModRouteTable.Empty);
        m.Tick(1.0 / 48000, 0, 0, 60, 0);
        m.EngineMods.Should().OnlyContain(v => v == 0);
        m.ShapeMods.Should().OnlyContain(v => v == 0);
    }

    [Fact]
    public void Routes_without_source_or_amount_are_dropped()
    {
        new ModRouteTable(
        [
            new ModRoute(ModSource.None, ModTargetKind.Engine, 0, 1),
            new ModRoute(ModSource.Lfo1, ModTargetKind.Engine, 0, 0),
            new ModRoute(ModSource.Lfo1, ModTargetKind.Engine, 0, double.NaN),
            new ModRoute(ModSource.Lfo1, ModTargetKind.Engine, 0, 0.3),
        ]).Routes.Should().ContainSingle();
    }

    private static SignalEngine NewEngine()
    {
        var e = new SignalEngine(48000);
        e.SetImmediate(EngineParam.Oversampling, 1);
        e.SetImmediate(EngineParam.DcBlocker, false);
        e.SetImmediate(EngineParam.Limiter, false);
        e.SetImmediate(EngineParam.MasterVolume, 1);
        e.SetImmediate(EngineParam.ShapeSize, 0.5);
        e.SetImmediate(EngineParam.Frequency, 100);
        e.SetScene(CircleScene.Instance);
        return e;
    }

    [Fact]
    public void Macro_routed_to_pitch_raises_the_drone_an_octave()
    {
        var e = NewEngine();
        e.Commands.TryEnqueue(EngineCommand.SetIndexed(EngineParam.Macro, 2, 0.5));
        e.Modulation.SetRoutes(new ModRouteTable([new ModRoute(ModSource.Macro3, ModTargetKind.Engine, (int)EngineModTarget.Pitch, 1)]));
        var buf = new float[2 * 48000];
        e.Render(buf);

        var crossings = 0;
        for (var i = 24000; i < 48000; i++)
        {
            if (buf[2 * (i - 1)] < 0 && buf[2 * i] >= 0)
            {
                crossings++;
            }
        }

        crossings.Should().BeInRange(99, 101); // 100 Hz × 2^(12/12) für 0,5 s
        e.ModMonitor.Get(ModSource.Macro3).Should().Be(0.5);
    }

    [Fact]
    public void Offset_and_rotation_targets_move_the_whole_picture()
    {
        var e = NewEngine();
        e.Commands.TryEnqueue(EngineCommand.SetIndexed(EngineParam.Macro, 0, 1));
        e.Modulation.SetRoutes(new ModRouteTable([new ModRoute(ModSource.Macro1, ModTargetKind.Engine, (int)EngineModTarget.OffsetX, 0.5)]));
        var buf = new float[2 * 4800];
        e.Render(buf);
        var meanX = Enumerable.Range(2400, 2400).Average(i => buf[2 * i]);
        meanX.Should().BeApproximately(0.25f, 0.02f); // Versatz 0,5 × Größe 0,5
    }

    [Fact]
    public void Shape_live_rotation_turns_one_shape_around_its_center()
    {
        var scene = new Scene();
        var line = ShapeRegistry.Create("line");
        line.Set(CommonParams.PosX, 0.5);
        scene.Shapes.Add(line);
        var compiled = SceneCompiler.Compile(scene);
        compiled.PartShapeIds.Should().Equal(line.Id);

        var mods = new double[ModulationState.MaxLiveShapes * 5];
        var ctx = default(SampleContext);
        compiled.Scene.Sample(0.1, in ctx, out var x0, out var y0);

        mods[(int)ShapeLiveParam.Rotation] = 90;
        ctx.ShapeMods = mods;
        ctx.HasShapeMods = true;
        compiled.Scene.Sample(0.1, in ctx, out var x1, out var y1);

        // Gedreht um den Mittelpunkt (0,5 | 0): Abstand zum Mittelpunkt bleibt gleich, Richtung um 90°.
        var d0 = new System.Numerics.Vector2(x0 - 0.5f, y0);
        var d1 = new System.Numerics.Vector2(x1 - 0.5f, y1);
        d1.Length().Should().BeApproximately(d0.Length(), 1e-4f);
        d1.X.Should().BeApproximately(-d0.Y, 1e-4f);
        d1.Y.Should().BeApproximately(d0.X, 1e-4f);
    }

    [Fact]
    public void Formulas_receive_lfo_and_macro_values()
    {
        var scene = new Scene();
        var f = ShapeRegistry.Create("formula");
        f.SetText("x", "macro4");
        f.SetText("y", "lfo2");
        scene.Shapes.Add(f);
        var e = NewEngine();
        e.SetImmediate(EngineParam.ShapeSize, 1);
        e.SetScene(SceneCompiler.Compile(scene).Scene);
        e.Commands.TryEnqueue(EngineCommand.SetIndexed(EngineParam.Macro, 3, 0.7));
        e.Commands.TryEnqueue(EngineCommand.SetIndexed(EngineParam.LfoShape, 1, (int)LfoShape.Square));
        e.Commands.TryEnqueue(EngineCommand.SetIndexed(EngineParam.LfoRate, 1, 0.01));
        var buf = new float[2 * 2400];
        e.Render(buf);
        buf[^2].Should().BeApproximately(0.7f, 1e-3f);
        buf[^1].Should().BeApproximately(1f, 1e-3f);
    }

    [Fact]
    public void Geometry_modulation_changes_a_copy_and_keeps_the_model()
    {
        var scene = new Scene();
        var star = ShapeRegistry.Create("star");
        star.Set("points", 5);
        var circle = ShapeRegistry.Create("circle");
        scene.Shapes.Add(star);
        scene.Shapes.Add(circle);

        var routes = new[] { new GeometryRoute(ModSource.Macro1, star.Id, "points", 0.5) };
        var modded = GeometryModulation.Apply(scene, routes, s => s == ModSource.Macro1 ? 0.5 : 0);

        star.Get("points").Should().Be(5);                                   // Modell unverändert
        var d = ShapeRegistry.FindParam("star", "points")!;
        modded.Shapes[0].Get("points").Should().Be(Math.Round(5 + (0.25 * (d.Max - d.Min))));
        modded.Shapes[0].Id.Should().Be(star.Id);
        modded.Shapes[1].Should().BeSameAs(circle);                          // nicht modulierte Shapes werden nicht kopiert
        GeometryModulation.Apply(scene, [], _ => 1).Should().BeSameAs(scene);

        // Werte bleiben im gültigen Bereich.
        var big = GeometryModulation.Apply(scene, [new GeometryRoute(ModSource.Macro1, star.Id, "points", 1)], _ => 10);
        big.Shapes[0].Get("points").Should().Be(d.Max);
    }

    [Fact]
    public void Modulated_rendering_does_not_allocate()
    {
        var scene = new Scene();
        scene.Shapes.Add(ShapeRegistry.Create("star"));
        scene.Shapes.Add(ShapeRegistry.Create("circle"));
        var e = NewEngine();
        e.SetImmediate(EngineParam.Oversampling, 4);
        e.SetScene(SceneCompiler.Compile(scene).Scene);
        e.Modulation.SetRoutes(new ModRouteTable(
        [
            new ModRoute(ModSource.Lfo1, ModTargetKind.Engine, (int)EngineModTarget.Pitch, 0.1),
            new ModRoute(ModSource.Lfo2, ModTargetKind.Engine, (int)EngineModTarget.Rotation, 0.5),
            new ModRoute(ModSource.Lfo3, ModTargetKind.ShapeLive, (int)ShapeLiveParam.ScaleX, 0.5),
            new ModRoute(ModSource.Lfo4, ModTargetKind.ShapeLive, 5 + (int)ShapeLiveParam.Rotation, 0.5),
        ]));
        var buf = new float[2 * 512];
        for (var i = 0; i < 300; i++)
        {
            e.Render(buf);
        }

        Thread.Sleep(200);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            e.Render(buf);
        }

        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
        buf.Should().OnlyContain(v => float.IsFinite(v));
    }
}
