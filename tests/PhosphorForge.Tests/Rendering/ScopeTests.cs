using PhosphorForge.Core.Engine;
using PhosphorForge.Rendering;
using SkiaSharp;

namespace PhosphorForge.Tests.Rendering;

public class ScopeTests
{
    [Fact]
    public void History_returns_latest_samples_in_order_across_wraparound()
    {
        var h = new ScopeHistory(16);
        var input = Enumerable.Range(0, 40).Select(i => new ScopeSample(i, -i)).ToArray();
        h.Append(input.AsSpan(0, 10));
        h.Append(input.AsSpan(10, 30));

        var dest = new ScopeSample[8];
        h.CopyLatest(dest).Should().Be(8);
        dest.Select(s => s.X).Should().Equal(32, 33, 34, 35, 36, 37, 38, 39);
    }

    [Fact]
    public void History_pulls_everything_from_engine_ring()
    {
        var engine = new SignalEngine();
        engine.SetScene(CircleScene.Instance);
        engine.Render(new float[2 * 10000]);
        var h = new ScopeHistory(4096);
        h.Pull(engine.ScopeOutput).Should().Be(10000);
        h.LastPulled.Should().Be(10000);
        engine.ScopeOutput.Count.Should().Be(0);
    }

    [Fact]
    public void Simple_renderer_draws_circle_bright_on_ring_and_dark_in_center()
    {
        var samples = Enumerable.Range(0, 2000)
            .Select(i => new ScopeSample(0.5f * MathF.Cos(i * MathF.Tau / 2000), 0.5f * MathF.Sin(i * MathF.Tau / 2000)))
            .ToArray();

        using var surface = SKSurface.Create(new SKImageInfo(200, 200, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var renderer = new SimpleScopeRenderer { ShowGrid = false };
        renderer.Render(surface.Canvas, 200, 200, samples);

        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        var radiusPx = 100 * 0.92f * 0.5f;
        var onRing = bitmap.GetPixel((int)Math.Round(100 + radiusPx), 100);
        var center = bitmap.GetPixel(100, 100);

        onRing.Green.Should().BeGreaterThan(150);
        center.Green.Should().BeLessThan(10);
    }
}
