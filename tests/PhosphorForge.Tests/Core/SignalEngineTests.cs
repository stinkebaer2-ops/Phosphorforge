using PhosphorForge.Core.Engine;

namespace PhosphorForge.Tests.Core;

public class SignalEngineTests
{
    private static SignalEngine CreateCircleEngine(double freq = 200, int rate = 48000)
    {
        var e = new SignalEngine(rate);
        e.SetScene(CircleScene.Instance);
        e.SetImmediate(EngineParam.Frequency, freq);
        e.SetImmediate(EngineParam.ShapeSize, 0.5);
        e.SetImmediate(EngineParam.MasterVolume, 1.0);
        e.SetImmediate(EngineParam.DcBlocker, false);
        e.SetImmediate(EngineParam.Oversampling, 1); // exakte Werte prüfen, ohne Filterlaufzeit
        return e;
    }

    [Fact]
    public void Circle_points_lie_on_circle_with_shape_size_radius()
    {
        var e = CreateCircleEngine();
        var buf = new float[2 * 4800];
        e.Render(buf);

        for (var i = 0; i < buf.Length; i += 2)
        {
            var r = MathF.Sqrt((buf[i] * buf[i]) + (buf[i + 1] * buf[i + 1]));
            r.Should().BeApproximately(0.5f, 1e-4f);
        }
    }

    [Fact]
    public void Repetition_rate_equals_frequency()
    {
        const double freq = 250;
        var e = CreateCircleEngine(freq);
        var buf = new float[2 * 48000];
        e.Render(buf);

        // Nulldurchgänge von Y nach oben zählen = Umläufe pro Sekunde
        var crossings = 0;
        for (var i = 2; i < buf.Length; i += 2)
        {
            if (buf[i - 1] < 0 && buf[i + 1] >= 0)
            {
                crossings++;
            }
        }

        crossings.Should().BeInRange((int)freq - 1, (int)freq + 1);
    }

    [Fact]
    public void Commands_are_applied_with_smoothing_so_there_are_no_jumps()
    {
        var e = CreateCircleEngine(100);
        var buf = new float[2 * 512];
        e.Render(buf);

        e.Commands.TryEnqueue(EngineCommand.Set(EngineParam.ShapeSize, 1.0)).Should().BeTrue();
        e.Render(buf);

        // Bei 100 Hz und 48 kHz ist der natürliche Schritt ≈ 2π·0.5·100/48000 ≈ 0.0065.
        // Ohne Glättung würde der Radius auf einen Schlag um 0.5 springen.
        for (var i = 2; i < buf.Length; i += 2)
        {
            Math.Abs(buf[i] - buf[i - 2]).Should().BeLessThan(0.02f);
        }
    }

    [Fact]
    public void Gate_off_fades_to_silence()
    {
        var e = CreateCircleEngine();
        e.Commands.TryEnqueue(EngineCommand.Set(EngineParam.Gate, false));
        var buf = new float[2 * 48000];
        e.Render(buf);
        Math.Abs(buf[^1]).Should().BeLessThan(1e-6f);
        Math.Abs(buf[^2]).Should().BeLessThan(1e-6f);
    }

    [Fact]
    public void Swap_and_invert_are_applied()
    {
        var e = CreateCircleEngine();
        e.SetImmediate(EngineParam.SwapXY, true);
        e.SetImmediate(EngineParam.InvertY, true);
        var buf = new float[2];
        e.Render(buf);
        // Phase 0 → Kreis (0.5, 0); getauscht (0, 0.5); Y invertiert → (0, -0.5)
        buf[0].Should().BeApproximately(0f, 1e-6f);
        buf[1].Should().BeApproximately(-0.5f, 1e-6f);
    }

    [Fact]
    public void Output_never_exceeds_unity_even_when_overdriven()
    {
        var e = new SignalEngine();
        e.SetScene(new ConstantScene(5f, -7f));
        e.SetImmediate(EngineParam.ShapeSize, 1);
        e.SetImmediate(EngineParam.MasterVolume, 1);
        e.SetImmediate(EngineParam.DcBlocker, false);
        var buf = new float[2 * 256];
        e.Render(buf);
        buf.Should().OnlyContain(v => v >= -1f && v <= 1f);
    }

    [Fact]
    public void Non_finite_scene_output_is_silenced()
    {
        var e = new SignalEngine();
        e.SetScene(new ConstantScene(float.NaN, float.PositiveInfinity));
        e.SetImmediate(EngineParam.DcBlocker, false);
        e.SetImmediate(EngineParam.Limiter, false);
        var buf = new float[2 * 16];
        e.Render(buf);
        buf.Should().OnlyContain(v => float.IsFinite(v) && Math.Abs(v) <= 1f);
    }

    [Fact]
    public void Scope_ring_receives_the_output_samples()
    {
        var e = CreateCircleEngine();
        var buf = new float[2 * 100];
        e.Render(buf);
        var scope = new ScopeSample[200];
        e.ScopeOutput.Read(scope).Should().Be(100);
        scope[10].X.Should().Be(buf[20]);
        scope[10].Y.Should().Be(buf[21]);
    }

    [Fact]
    public void Meters_report_peak_and_frames()
    {
        var e = CreateCircleEngine();
        e.Render(new float[2 * 1000]);
        e.Meters.RenderedFrames.Should().Be(1000);
        e.Meters.PeakLeft.Should().BeApproximately(0.5f, 0.01f);
    }

    [Fact]
    public void Render_does_not_allocate()
    {
        var e = CreateCircleEngine();
        var buf = new float[2 * 512];
        for (var i = 0; i < 500; i++)
        {
            e.Render(buf); // Aufwärmen (JIT, Tiered Compilation: Tier-Up nach 30 Aufrufen)
        }

        e.Commands.TryEnqueue(EngineCommand.Set(EngineParam.Frequency, 300));
        Thread.Sleep(200); // Hintergrund-JIT abschließen lassen
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            e.Render(buf);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        allocated.Should().Be(0);
    }

    private sealed class ConstantScene(float x, float y) : CompiledScene
    {
        public override void Sample(double phase, ref readonly SampleContext context, out float sx, out float sy)
        {
            sx = x;
            sy = y;
        }
    }
}
