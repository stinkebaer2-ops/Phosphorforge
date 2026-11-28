using PhosphorForge.Core.Dsp;

namespace PhosphorForge.Tests.Core;

public class DspTests
{
    [Fact]
    public void SmoothedValue_reaches_target_without_overshoot()
    {
        var s = new SmoothedValue(0, 10, 48000);
        s.Target = 1;
        double last = 0;
        for (var i = 0; i < 48000; i++)
        {
            var v = s.Next();
            v.Should().BeGreaterThanOrEqualTo(last).And.BeLessThanOrEqualTo(1);
            last = v;
        }

        last.Should().Be(1);
    }

    [Fact]
    public void SmoothedValue_time_constant_is_about_63_percent()
    {
        var s = new SmoothedValue(0, 10, 48000);
        s.Target = 1;
        for (var i = 0; i < 480; i++)
        {
            s.Next();
        }

        s.Current.Should().BeApproximately(1 - Math.Exp(-1), 0.01);
    }

    [Fact]
    public void DcBlocker_removes_constant_offset()
    {
        var dc = new DcBlocker(5, 48000);
        float y = 0;
        for (var i = 0; i < 48000; i++)
        {
            y = dc.Process(0.5f);
        }

        Math.Abs(y).Should().BeLessThan(0.001f);
    }

    [Fact]
    public void DcBlocker_passes_audio_frequencies_nearly_unchanged()
    {
        var dc = new DcBlocker(5, 48000);
        var peak = 0f;
        for (var i = 0; i < 48000; i++)
        {
            var y = dc.Process(MathF.Sin(2 * MathF.PI * 220 * i / 48000f));
            if (i > 24000)
            {
                peak = MathF.Max(peak, MathF.Abs(y));
            }
        }

        peak.Should().BeInRange(0.99f, 1.01f);
    }

    [Theory]
    [InlineData(0.5f, 0.5f)]
    [InlineData(-0.85f, -0.85f)]
    public void SoftClipper_is_linear_below_threshold(float x, float expected)
    {
        SoftClipper.Process(x).Should().Be(expected);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(5f)]
    [InlineData(1000f)]
    [InlineData(float.PositiveInfinity)]
    public void SoftClipper_never_exceeds_one(float x)
    {
        SoftClipper.Process(x).Should().BeInRange(0.85f, 1f);
        SoftClipper.Process(-x).Should().BeInRange(-1f, -0.85f);
    }

    [Fact]
    public void SoftClipper_maps_nan_to_zero()
    {
        SoftClipper.Process(float.NaN).Should().Be(0f);
    }
}
