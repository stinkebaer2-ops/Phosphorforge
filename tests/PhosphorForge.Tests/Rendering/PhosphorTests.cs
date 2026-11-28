using System.Diagnostics;
using PhosphorForge.Core.Engine;
using PhosphorForge.Rendering;
using PhosphorForge.Rendering.Phosphor;
using SkiaSharp;

namespace PhosphorForge.Tests.Rendering;

public class PhosphorTests
{
    private static readonly PhosphorSettings Settings = new() { BeamWidth = 2f, PersistenceMs = 60f, Intensity = 1f, Glow = 0f };

    private static ScopeSample[] Line(float x0, float x1, float y, int samples) =>
        Enumerable.Range(0, samples).Select(i => new ScopeSample(x0 + ((x1 - x0) * i / (samples - 1f)), y)).ToArray();

    private static float Total(PhosphorSimulator sim)
    {
        double sum = 0;
        foreach (var v in sim.Accumulation)
        {
            sum += v;
        }

        return (float)sum;
    }

    [Fact]
    public void Beam_kernel_phases_are_normalized()
    {
        var k = new BeamKernel(1.7f);
        for (var p = 0; p < BeamKernel.Phases; p++)
        {
            k.Weights.AsSpan(p * k.Size, k.Size).ToArray().Sum().Should().BeApproximately(1f, 1e-5f);
        }
    }

    [Fact]
    public void Deposited_energy_is_proportional_to_time_not_to_path_length()
    {
        // Gleiche Anzahl Samples (= gleiche Zeit), aber doppelte Strecke → gleiche Gesamtenergie.
        var a = new PhosphorSimulator();
        a.Resize(400, 400);
        a.Deposit(Line(-0.3f, 0.3f, 0, 200), 48000, Settings);

        var b = new PhosphorSimulator();
        b.Resize(400, 400);
        b.Deposit(Line(-0.6f, 0.6f, 0, 200), 48000, Settings);

        Total(a).Should().BeApproximately(Total(b), Total(a) * 0.01f);
    }

    [Fact]
    public void Slow_beam_is_brighter_than_fast_beam()
    {
        var slow = new PhosphorSimulator();
        slow.Resize(400, 400);
        slow.Deposit(Line(-0.5f, 0.5f, 0, 400), 48000, Settings);

        var fast = new PhosphorSimulator();
        fast.Resize(400, 400);
        fast.Deposit(Line(-0.5f, 0.5f, 0, 100), 48000, Settings);

        var center = (200 * 400) + 200;
        slow.Accumulation[center].Should().BeGreaterThan(fast.Accumulation[center] * 3.5f);
    }

    [Fact]
    public void Persistence_decays_exponentially()
    {
        var sim = new PhosphorSimulator();
        sim.Resize(100, 100);
        sim.Deposit(Line(-0.5f, 0.5f, 0, 100), 48000, Settings);
        var before = Total(sim);
        sim.Decay(0.060, 60f);
        Total(sim).Should().BeApproximately(before * MathF.Exp(-1), before * 0.001f);
    }

    [Fact]
    public void Beam_stays_continuous_across_frames()
    {
        // Zwei Frames, die direkt aneinander anschließen, ergeben dieselbe Linie wie ein Frame.
        var line = Line(-0.5f, 0.5f, 0.2f, 300);
        var one = new PhosphorSimulator();
        one.Resize(200, 200);
        one.Deposit(line, 48000, Settings);

        var two = new PhosphorSimulator();
        two.Resize(200, 200);
        two.Deposit(line.AsSpan(0, 150), 48000, Settings);
        two.Deposit(line.AsSpan(150), 48000, Settings);

        Total(two).Should().BeApproximately(Total(one), Total(one) * 0.01f);
    }

    [Fact]
    public void Tonemap_is_black_at_zero_and_monotonic()
    {
        var look = PhosphorLook.ClassicGreen;
        PhosphorTonemap.Map(0, look).Should().Be(0xFF000000u);
        var lastG = -1;
        for (var v = 0f; v < 40f; v += 0.25f)
        {
            var g = (int)((PhosphorTonemap.Map(v, look) >> 8) & 0xFF);
            g.Should().BeGreaterThanOrEqualTo(lastG);
            lastG = g;
        }

        // Sehr helle Stellen laufen Richtung Weiß (Kernfarbe).
        var hot = PhosphorTonemap.Map(30f, look);
        ((hot >> 16) & 0xFF).Should().BeGreaterThan(200);
    }

    [Fact]
    public void Bloom_spreads_light_around_the_beam()
    {
        var sim = new PhosphorSimulator();
        sim.Resize(200, 200);
        sim.Deposit(Line(-0.1f, 0.1f, 0, 2000), 48000, Settings);

        var noGlow = new uint[200 * 200];
        sim.Render(noGlow, 200, new PhosphorSettings { Glow = 0 });
        var withGlow = new uint[200 * 200];
        sim.Render(withGlow, 200, new PhosphorSettings { Glow = 2 });

        var probe = (130 * 200) + 100; // 30 px unterhalb der Linie
        ((noGlow[probe] >> 8) & 0xFF).Should().Be(0);
        ((withGlow[probe] >> 8) & 0xFF).Should().BeGreaterThan(0);
    }

    [Fact]
    public void Renderer_draws_glowing_circle_with_dark_center()
    {
        using var renderer = new PhosphorRenderer();
        renderer.Settings.ShowGrid = false;
        var engine = new SignalEngine();
        engine.SetScene(CircleScene.Instance);
        engine.SetImmediate(EngineParam.Frequency, 110);
        engine.SetImmediate(EngineParam.ShapeSize, 0.8);
        engine.SetImmediate(EngineParam.MasterVolume, 1);
        engine.SetImmediate(EngineParam.DcBlocker, false);
        var buf = new float[2 * 800];
        var samples = new ScopeSample[800];

        using var surface = SKSurface.Create(new SKImageInfo(300, 300));
        for (var frame = 0; frame < 20; frame++)
        {
            engine.Render(buf);
            var n = engine.ScopeOutput.Read(samples);
            renderer.RenderFrame(surface.Canvas, 300, 300, samples.AsSpan(0, n), 48000, 800 / 48000.0);
        }

        using var image = surface.Snapshot();
        using var bmp = SKBitmap.FromImage(image);
        var r = 300 * 0.46f * 0.8f; // Pixelradius bei Größe 0.8 (Soft-Clip greift erst über 0.85)
        var ring = bmp.GetPixel((int)(150 + r), 150);
        ring.Green.Should().BeGreaterThan(120);
        bmp.GetPixel(150, 150).Green.Should().BeLessThan(20);
    }

    [Fact]
    public void Full_hd_frame_renders_fast_enough_for_realtime()
    {
        using var renderer = new PhosphorRenderer();
        renderer.Settings.Glow = 1f;
        renderer.Settings.AutoQuality = false; // volle Auflösung messen
        var samples = Enumerable.Range(0, 3200)
            .Select(i => new ScopeSample(0.8f * MathF.Cos(i * 0.05f), 0.8f * MathF.Sin(i * 0.07f)))
            .ToArray();
        using var surface = SKSurface.Create(new SKImageInfo(1200, 1000));

        for (var i = 0; i < 3; i++)
        {
            renderer.RenderFrame(surface.Canvas, 1200, 1000, samples, 192000, 1 / 60.0); // Aufwärmen
        }

        var sw = Stopwatch.StartNew();
        const int frames = 10;
        for (var i = 0; i < frames; i++)
        {
            renderer.RenderFrame(surface.Canvas, 1200, 1000, samples, 192000, 1 / 60.0);
        }

        var msPerFrame = sw.Elapsed.TotalMilliseconds / frames;
        // Großzügige Grenze, damit CI-Maschinen nicht flackern; Ziel auf einem Desktop ist < 10 ms.
        msPerFrame.Should().BeLessThan(150);
        Console.WriteLine($"Phosphor 1200x1000 inkl. Bloom: {msPerFrame:0.0} ms/Frame");
    }
}
