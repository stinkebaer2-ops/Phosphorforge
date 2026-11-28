using PhosphorForge.Core.Formulas;

namespace PhosphorForge.Tests.Core;

public class FormulaCompilerTests
{
    private static double Eval(string formula, double t = 0, double time = 0)
    {
        var r = FormulaCompiler.Compile(formula);
        r.Success.Should().BeTrue(r.Error);
        var v = new double[FormulaVariables.Count];
        v[FormulaVariables.T] = t;
        v[FormulaVariables.Time] = time;
        return r.Formula!.Evaluate(v);
    }

    [Theory]
    [InlineData("1 + 2 * 3", 7)]
    [InlineData("2 ^ 3", 8)]
    [InlineData("2 ** 3", 8)]
    [InlineData("-(3)", -3)]
    [InlineData("7 % 3", 1)]
    [InlineData("-1 % 3", 2)]
    [InlineData("1 < 2", 1)]
    [InlineData("1 < 2 && 2 < 1", 0)]
    [InlineData("1 > 2 ? 5 : 6", 6)]
    [InlineData("if(1, 4, 5)", 4)]
    [InlineData("clamp(5, 0, 1)", 1)]
    [InlineData("lerp(2, 4, 0.5)", 3)]
    [InlineData("max(2, 3) + min(2, 3)", 5)]
    [InlineData("abs(-2.5)", 2.5)]
    [InlineData("pow(3, 2)", 9)]
    [InlineData("saw(0.25)", -0.5)]
    [InlineData("tri(0.5)", 1)]
    [InlineData("square(0.75)", -1)]
    [InlineData("floor(2.7) + ceil(0.2)", 3)]
    public void Evaluates_operators_and_functions(string formula, double expected)
    {
        Eval(formula).Should().BeApproximately(expected, 1e-9);
    }

    [Fact]
    public void Uses_variables_and_constants()
    {
        Eval("sin(tau * t)", t: 0.25).Should().BeApproximately(1, 1e-12);
        Eval("cos(2 * pi * t) * time", t: 0, time: 3).Should().BeApproximately(3, 1e-12);
        Eval("T + Time", t: 1, time: 2).Should().Be(3, "Groß-/Kleinschreibung ist egal");
    }

    [Fact]
    public void Detects_time_varying_formulas()
    {
        FormulaCompiler.Compile("sin(tau*t)").Formula!.IsTimeVarying.Should().BeFalse();
        FormulaCompiler.Compile("sin(tau*t + time)").Formula!.IsTimeVarying.Should().BeTrue();
        FormulaCompiler.Compile("cos(t) * lfo2").Formula!.IsTimeVarying.Should().BeTrue();
        FormulaCompiler.Compile("pi * t").Formula!.IsTimeVarying.Should().BeFalse();
    }

    [Theory]
    [InlineData("sin(t")]
    [InlineData("1 +")]
    [InlineData("*2")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("foo(t)")]
    [InlineData("sin(t, 2)")]
    [InlineData("x * 2")]
    [InlineData("'text'")]
    [InlineData("System.IO.File.Delete('a')")]
    public void Invalid_input_returns_error_instead_of_throwing(string formula)
    {
        var r = FormulaCompiler.Compile(formula);
        r.Success.Should().BeFalse();
        r.Error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Unknown_identifier_error_points_at_its_position()
    {
        var r = FormulaCompiler.Compile("sin(t) + wobble");
        r.ErrorPosition.Should().Be(9);
        r.Error.Should().Contain("wobble");
    }

    [Fact]
    public void Results_are_cached()
    {
        var a = FormulaCompiler.Compile("t * 3 + 1");
        var b = FormulaCompiler.Compile("t * 3 + 1");
        ReferenceEquals(a, b).Should().BeTrue();
    }

    [Fact]
    public void Division_by_zero_does_not_throw()
    {
        double.IsInfinity(Eval("1 / 0")).Should().BeTrue();
    }

    [Fact]
    public void Noise_is_smooth_and_bounded()
    {
        double prev = FormulaFunctions.Noise(0);
        for (var x = 0.01; x < 50; x += 0.01)
        {
            var n = FormulaFunctions.Noise(x);
            n.Should().BeInRange(-1, 1);
            Math.Abs(n - prev).Should().BeLessThan(0.05);
            prev = n;
        }
    }
}
