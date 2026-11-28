using PhosphorForge.Core.Effects;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Shapes;

namespace PhosphorForge.Tests.Core;

public class EffectTests
{
    private static EffectChain Chain(params EffectDefinition[] defs) => EffectChain.Create(defs, 48000, master: true);

    private static (float X, float Y) Run(EffectChain chain, float x, float y, double time = 0)
    {
        var ctx = default(SampleContext);
        ctx.Time = time;
        chain.Process(ref x, ref y, 0, in ctx);
        return (x, y);
    }

    [Fact]
    public void Registry_has_ten_effects_with_valid_defaults()
    {
        EffectRegistry.All.Should().HaveCount(10);
        foreach (var t in EffectRegistry.All)
        {
            var d = EffectRegistry.Create(t.Id);
            foreach (var p in t.Params)
            {
                d.Get(p.Key).Should().Be(p.Default);
            }

            // Jeder Effekt verarbeitet beliebige Eingaben ohne NaN.
            var chain = EffectChain.Create([d], 48000, master: t.ForMaster);
            var ctx = default(SampleContext);
            for (var i = 0; i < 2000; i++)
            {
                ctx.Time = i / 48000.0;
                var x = MathF.Sin(i * 0.01f) * 3;
                var y = MathF.Cos(i * 0.013f) * 3;
                chain.Process(ref x, ref y, i % 3, in ctx);
                float.IsFinite(x).Should().BeTrue(t.Id);
                float.IsFinite(y).Should().BeTrue(t.Id);
            }
        }
    }

    [Fact]
    public void Spin_rotates_by_angle_plus_speed_times_time()
    {
        var d = EffectRegistry.Create("spin");
        d.Set("angle", 90);
        d.Set("speed", 90);
        var (x, y) = Run(Chain(d), 1, 0, time: 1); // 90° + 90° = 180°
        x.Should().BeApproximately(-1, 1e-5f);
        y.Should().BeApproximately(0, 1e-5f);
    }

    [Fact]
    public void Bypass_and_wrong_location_skip_the_effect()
    {
        var spin = EffectRegistry.Create("spin");
        spin.Bypass = true;
        Chain(spin).IsEmpty.Should().BeTrue();

        EffectChain.Create([EffectRegistry.Create("echo")], 48000, master: false).IsEmpty.Should().BeTrue();
        EffectChain.Create([EffectRegistry.Create("kaleido")], 48000, master: true).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Effects_run_in_list_order()
    {
        var mirror = EffectRegistry.Create("mirror");
        mirror.Set("mode", 2); // an X falten: x = |x|
        var spin = EffectRegistry.Create("spin");
        spin.Set("angle", 180);
        spin.Set("speed", 0);

        Run(Chain(mirror, spin), -0.5f, 0).X.Should().BeApproximately(-0.5f, 1e-5f); // erst falten, dann drehen
        Run(Chain(spin, mirror), -0.5f, 0).X.Should().BeApproximately(0.5f, 1e-5f);  // erst drehen, dann falten
    }

    [Fact]
    public void Quantize_snaps_to_grid_and_saturation_stays_in_range()
    {
        var q = EffectRegistry.Create("quantize");
        q.Set("steps", 4);
        Run(Chain(q), 0.3f, -0.8f).Should().Be((0.5f, -1f));

        var sat = EffectRegistry.Create("saturate");
        sat.Set("drive", 10);
        var (x, _) = Run(Chain(sat), 5, 0);
        x.Should().BeApproximately(1, 1e-3f);
        sat.Set("mode", 1); // falten
        var (fx, _) = Run(Chain(sat), 0.15f, 0);
        fx.Should().BeInRange(-1, 1);
    }

    [Fact]
    public void Lowpass_smooths_steps()
    {
        var lp = EffectRegistry.Create("lowpass");
        lp.Set("cutoff", 100);
        var chain = Chain(lp);
        var ctx = default(SampleContext);
        float x = 0, y = 0;
        for (var i = 0; i < 48; i++)
        {
            x = 1;
            y = 0;
            chain.Process(ref x, ref y, 0, in ctx);
        }

        x.Should().BeGreaterThan(0.05f).And.BeLessThan(0.6f); // 1 ms nach dem Sprung: noch nicht oben
    }

    [Fact]
    public void Echo_repeats_after_the_delay_and_survives_a_rebuild()
    {
        var echo = EffectRegistry.Create("echo");
        echo.Set("time", 10);
        echo.Set("mix", 1);
        echo.Set("feedback", 0);
        var chain = Chain(echo);
        var ctx = default(SampleContext);
        var outX = new float[1000];
        for (var i = 0; i < 1000; i++)
        {
            float x = i == 0 ? 1 : 0, y = 0;
            chain.Process(ref x, ref y, 0, in ctx);
            outX[i] = x;
        }

        outX[480].Should().BeApproximately(1, 1e-6f); // 10 ms bei 48 kHz
        outX.Where((_, i) => i != 480).Should().OnlyContain(v => MathF.Abs(v) < 1e-6f);

        // Neu gebaute Kette mit gleicher Effekt-Id übernimmt den Puffer: Echo eines Impulses kurz vor dem Umbau kommt trotzdem.
        var c1 = Chain(echo);
        for (var i = 0; i < 100; i++)
        {
            float x = i == 0 ? 1 : 0, y = 0;
            c1.Process(ref x, ref y, 0, in ctx);
        }

        var c2 = Chain(echo);
        c2.AdoptState(c1);
        var found = false;
        for (var i = 100; i < 600; i++)
        {
            float x = 0, y = 0;
            c2.Process(ref x, ref y, 0, in ctx);
            found |= i == 480 && MathF.Abs(x - 1) < 1e-6f;
        }

        found.Should().BeTrue();
    }

    [Fact]
    public void Kaleidoscope_on_a_shape_draws_rotated_copies_around_its_center()
    {
        var scene = new Scene();
        var circle = ShapeRegistry.Create("circle");
        circle.Set(CommonParams.PosX, 0.3);
        circle.Set("radius", 0.1);
        var k = EffectRegistry.Create("kaleido");
        k.Set("copies", 4);
        k.Set("offset", 0.5);
        circle.Effects.Add(k);
        scene.Shapes.Add(circle);
        var compiled = SceneCompiler.Compile(scene).Scene;

        // Mittelpunkte der 4 Kopien: Shape-Mitte + 0,5 in 4 Richtungen.
        var ctx = default(SampleContext);
        var centers = new List<(double X, double Y)>();
        for (var c = 0; c < 4; c++)
        {
            double sx = 0, sy = 0;
            for (var j = 0; j < 100; j++)
            {
                compiled.Sample((c + ((j + 0.5) / 100.0)) / 4.0, in ctx, out var x, out var y);
                sx += x;
                sy += y;
            }

            centers.Add((sx / 100, sy / 100));
        }

        centers[0].X.Should().BeApproximately(0.3, 0.03);
        centers[0].Y.Should().BeApproximately(0.5, 0.03);
        centers[1].X.Should().BeApproximately(0.3 - 0.5, 0.03);
        centers[2].Y.Should().BeApproximately(-0.5, 0.03);
    }

    [Fact]
    public void Shape_clone_copies_effects()
    {
        var s = ShapeRegistry.Create("star");
        s.Effects.Add(EffectRegistry.Create("twist"));
        var c = s.Clone();
        c.Effects.Should().ContainSingle();
        c.Effects[0].Should().NotBeSameAs(s.Effects[0]);
        c.Effects[0].Set("amount", 10);
        s.Effects[0].Get("amount").Should().Be(180);
    }

    [Fact]
    public void Master_effects_in_the_engine_do_not_allocate()
    {
        var e = new SignalEngine(48000);
        e.SetScene(CircleScene.Instance);
        e.SetMasterEffects(EffectChain.Create(
            [EffectRegistry.Create("lowpass"), EffectRegistry.Create("echo"), EffectRegistry.Create("wave"), EffectRegistry.Create("spin")],
            48000, master: true));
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
