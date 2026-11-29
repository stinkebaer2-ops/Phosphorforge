using PhosphorForge.Core.Project;
using PhosphorForge.Core.Rendering;
using PhosphorForge.Tests.Localization;

namespace PhosphorForge.Tests.Core;

/// <summary>Mitgelieferte Presets und Demo-Projekte: laden ohne Warnung und erzeugen ein sichtbares, gesundes Signal.</summary>
public class ShippedContentTests
{
    private const int Rate = 48000;

    public static TheoryData<string> Presets() =>
        [.. Directory.EnumerateFiles(Path.Combine(LocalizationKeys.RepoRoot(), "presets"), "*.pfpreset").Order().Select(f => Path.GetFileName(f))];

    public static TheoryData<string> Demos() =>
        [.. Directory.EnumerateFiles(Path.Combine(LocalizationKeys.RepoRoot(), "demos"), "*.pfproj").Order().Select(f => Path.GetFileName(f))];

    [Fact]
    public void There_are_at_least_twenty_presets_and_three_demos()
    {
        Presets().Count.Should().BeGreaterThanOrEqualTo(20);
        Demos().Count.Should().BeGreaterThanOrEqualTo(3);
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public void Preset_loads_cleanly_and_draws(string file)
    {
        var warnings = new List<string>();
        var preset = PresetSerializer.LoadFile(Path.Combine(LocalizationKeys.RepoRoot(), "presets", file), warnings);
        warnings.Should().BeEmpty();
        preset.Kind.Should().Be(PresetKind.Scene);
        preset.Project.Should().NotBeNull();
        preset.Description.Should().NotBeNullOrWhiteSpace();
        preset.Tags.Should().NotBeEmpty();

        CheckSignal(Render(preset.Project!, 2.0), 0.5, 2.0);
    }

    [Theory]
    [MemberData(nameof(Demos))]
    public void Demo_loads_cleanly_and_plays(string file)
    {
        var warnings = new List<string>();
        var doc = ProjectSerializer.LoadFile(Path.Combine(LocalizationKeys.RepoRoot(), "demos", file), warnings);
        warnings.Should().BeEmpty();
        doc.Timeline.Notes.Should().NotBeEmpty();
        doc.Timeline.Lanes.Should().NotBeEmpty();

        var length = ProjectRenderer.DefaultDurationSeconds(doc, null);
        length.Should().BeInRange(8, 120);
        CheckSignal(Render(doc, length), 0, length);
    }

    [Fact]
    public void Clock_preset_follows_the_time_of_day()
    {
        var preset = PresetSerializer.LoadFile(Path.Combine(LocalizationKeys.RepoRoot(), "presets", "11-uhr.pfpreset"));
        var three = Render(preset.Project!, 0.2, clockStart: 3 * 3600);
        var threeAgain = Render(preset.Project!, 0.2, clockStart: 3 * 3600);
        var nine = Render(preset.Project!, 0.2, clockStart: 9 * 3600);
        three.Should().Equal(threeAgain);
        three.Should().NotEqual(nine);
    }

    private static float[] Render(ProjectDocument doc, double seconds, double clockStart = 12 * 3600)
    {
        var r = new ProjectRenderer(doc, Rate) { ClockStart = clockStart };
        var output = new List<float>();
        r.RenderTo(seconds, s => output.AddRange(s.ToArray()));
        return [.. output];
    }

    /// <summary>Kein NaN, nichts über Vollaussteuerung, und das Bild ist zweidimensional (keine Linie, kein Punkt).</summary>
    private static void CheckSignal(float[] s, double fromSec, double toSec)
    {
        s.Should().OnlyContain(v => float.IsFinite(v) && Math.Abs(v) <= 1.0001f);
        var a = (int)(fromSec * Rate);
        var b = (int)(toSec * Rate);
        double mx = 0, my = 0;
        for (var i = a; i < b; i++)
        {
            mx += s[2 * i];
            my += s[(2 * i) + 1];
        }

        mx /= b - a;
        my /= b - a;
        double vx = 0, vy = 0;
        for (var i = a; i < b; i++)
        {
            vx += Math.Pow(s[2 * i] - mx, 2);
            vy += Math.Pow(s[(2 * i) + 1] - my, 2);
        }

        Math.Sqrt(vx / (b - a)).Should().BeGreaterThan(0.03, "X muss sich bewegen");
        Math.Sqrt(vy / (b - a)).Should().BeGreaterThan(0.03, "Y muss sich bewegen");
    }
}
