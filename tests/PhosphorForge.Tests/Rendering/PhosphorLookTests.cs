using PhosphorForge.Rendering;

namespace PhosphorForge.Tests.Rendering;

public class PhosphorLookTests
{
    [Fact]
    public void Built_in_looks_have_unique_ids()
    {
        PhosphorLook.BuiltIn.Select(l => l.Id).Should().OnlyHaveUniqueItems();
        PhosphorLook.BuiltIn.Should().HaveCount(6);
    }

    [Fact]
    public void Srgb_to_linear_conversion_hits_known_points()
    {
        var c = LinearColor.FromSrgb(0, 255, 188);
        c.R.Should().Be(0f);
        c.G.Should().BeApproximately(1f, 1e-6f);
        c.B.Should().BeApproximately(0.5029f, 1e-3f);
    }

    [Fact]
    public void Custom_look_core_is_brighter_than_beam()
    {
        var look = PhosphorLook.Custom(200, 40, 40);
        look.Core.G.Should().BeGreaterThan(look.Beam.G);
        look.Core.B.Should().BeGreaterThan(look.Beam.B);
    }
}
