using PhosphorForge.Core.Dsp;

namespace PhosphorForge.Tests.Core;

public class FastMathTests
{
    [Fact]
    public void SinCos_matches_the_library_over_a_wide_range()
    {
        double worst = 0;
        for (var x = -1000.0; x <= 1000.0; x += 0.0137)
        {
            FastMath.SinCos(x, out var s, out var c);
            worst = Math.Max(worst, Math.Max(Math.Abs(s - Math.Sin(x)), Math.Abs(c - Math.Cos(x))));
        }

        worst.Should().BeLessThan(1e-8);
    }

    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(0.25, 1, 0)]
    [InlineData(0.5, 0, -1)]
    [InlineData(-0.25, -1, 0)]
    [InlineData(1e6 + 0.75, -1, 0)]
    public void Turns_hit_the_quadrants_exactly(double turns, double sin, double cos)
    {
        FastMath.SinCosTurns(turns, out var s, out var c);
        s.Should().BeApproximately(sin, 1e-12);
        c.Should().BeApproximately(cos, 1e-12);
    }

    [Fact]
    public void Non_finite_input_gives_a_safe_value()
    {
        FastMath.SinCos(double.NaN, out var s, out var c);
        (s, c).Should().Be((0.0, 1.0));
        FastMath.Sin(double.PositiveInfinity).Should().Be(0);
    }

    [Fact]
    public void Tanh_is_close_monotonic_and_bounded()
    {
        float previous = -2;
        for (var x = -20f; x <= 20f; x += 0.001f)
        {
            var t = FastMath.Tanh(x);
            Math.Abs(t - Math.Tanh(x)).Should().BeLessThan(2e-4);
            t.Should().BeInRange(-1f, 1f);
            t.Should().BeGreaterThanOrEqualTo(previous);
            previous = t;
        }
    }
}
