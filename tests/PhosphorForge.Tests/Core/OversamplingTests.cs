using PhosphorForge.Core.Dsp;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Shapes;

namespace PhosphorForge.Tests.Core;

public class OversamplingTests
{
    private static double Gain(HalfbandDecimator dec, double freqOverInputRate)
    {
        // Amplitude über den Effektivwert (Spitzenwert verfälscht bei wenigen Samples pro Periode).
        double sumSq = 0;
        var count = 0;
        for (var n = 0; n < 16000; n += 2)
        {
            var a = Math.Sin(Math.Tau * freqOverInputRate * n);
            var b = Math.Sin(Math.Tau * freqOverInputRate * (n + 1));
            var y = dec.Process(a, b);
            if (n > 400)
            {
                sumSq += y * y;
                count++;
            }
        }

        return Math.Sqrt(2 * sumSq / count);
    }

    [Fact]
    public void Halfband_has_unity_dc_gain()
    {
        var dec = new HalfbandDecimator();
        double y = 0;
        for (var i = 0; i < 200; i++)
        {
            y = dec.Process(1, 1);
        }

        y.Should().BeApproximately(1, 1e-9);
    }

    [Fact]
    public void Halfband_passes_low_frequencies_and_blocks_alias_band()
    {
        new HalfbandDecimator().Invoking(d => Gain(d, 0.05)).Should().NotThrow();
        Gain(new HalfbandDecimator(), 0.05).Should().BeInRange(0.99, 1.01);   // weit unter der neuen Nyquist-Grenze
        Gain(new HalfbandDecimator(), 0.40).Should().BeLessThan(0.003);       // würde sonst auf 0.1 zurückfalten
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Oversampled_circle_matches_plain_circle_after_filter_latency(int factor)
    {
        static float[] Run(int os)
        {
            var e = new SignalEngine();
            e.SetScene(CircleScene.Instance);
            e.SetImmediate(EngineParam.Frequency, 100);
            e.SetImmediate(EngineParam.ShapeSize, 0.5);
            e.SetImmediate(EngineParam.MasterVolume, 1);
            e.SetImmediate(EngineParam.DcBlocker, false);
            e.SetImmediate(EngineParam.Oversampling, os);
            var buf = new float[2 * 4800];
            e.Render(buf);
            return buf;
        }

        var os = Run(factor);
        // Radius bleibt (nach dem Einschwingen) 0.5 – das Filter verändert tiefe Frequenzen nicht.
        for (var i = 2 * 200; i < os.Length; i += 2)
        {
            var r = MathF.Sqrt((os[i] * os[i]) + (os[i + 1] * os[i + 1]));
            r.Should().BeApproximately(0.5f, 0.002f);
        }
    }

    [Fact]
    public void Scene_change_crossfades_without_jump()
    {
        var e = new SignalEngine();
        e.SetImmediate(EngineParam.Oversampling, 1);
        e.SetImmediate(EngineParam.DcBlocker, false);
        e.SetImmediate(EngineParam.ShapeSize, 1);
        e.SetImmediate(EngineParam.MasterVolume, 1);
        e.SetImmediate(EngineParam.Frequency, 50);
        e.SetScene(new ConstantScene(-0.5f));
        var buf = new float[2 * 256];
        e.Render(buf);

        e.SetScene(new ConstantScene(0.5f));
        buf = new float[2 * 2048]; // länger als die Überblendzeit (12 ms)
        e.Render(buf);
        for (var i = 2; i < buf.Length; i += 2)
        {
            Math.Abs(buf[i] - buf[i - 2]).Should().BeLessThan(0.02f);
        }

        buf[^2].Should().BeApproximately(0.5f, 1e-5f);
    }

    [Fact]
    public void Nan_from_scene_does_not_poison_filters()
    {
        var e = new SignalEngine();
        e.SetImmediate(EngineParam.Oversampling, 4);
        e.SetImmediate(EngineParam.DcBlocker, false);
        e.SetImmediate(EngineParam.SceneCrossfadeMs, 0);
        e.SetScene(new ConstantScene(float.NaN));
        var buf = new float[2 * 128];
        e.Render(buf);
        e.SetScene(new ConstantScene(0.3f));
        e.Render(new float[2 * 512]);
        e.Render(buf);
        buf[^2].Should().BeApproximately(0.3f * 0.8f * 0.8f, 1e-3f);
    }

    [Fact]
    public void Rendering_a_compiled_scene_with_live_formula_does_not_allocate()
    {
        var scene = new Scene();
        scene.Shapes.Add(ShapeRegistry.Create("star"));
        var f = ShapeRegistry.Create("formula");
        f.SetText("x", "0.5 * cos(tau * t + time)");
        f.SetText("y", "0.5 * sin(tau * t * 2) * lfo1");
        scene.Shapes.Add(f);

        var e = new SignalEngine();
        e.SetImmediate(EngineParam.Oversampling, 4);
        e.SetScene(SceneCompiler.Compile(scene).Scene);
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
    }

    private sealed class ConstantScene(float v) : CompiledScene
    {
        public override void Sample(double phase, ref readonly SampleContext context, out float x, out float y)
        {
            x = v;
            y = v;
        }
    }
}
