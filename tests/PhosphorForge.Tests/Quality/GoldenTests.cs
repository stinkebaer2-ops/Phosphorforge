using PhosphorForge.Core.AudioFiles;
using PhosphorForge.Core.Project;
using PhosphorForge.Core.Rendering;
using PhosphorForge.Tests.Localization;
using Xunit.Abstractions;

namespace PhosphorForge.Tests.Quality;

/// <summary>
/// Golden-Tests: Referenz-Renderings ausgewählter Presets liegen als kleine WAVs (16 Bit, 24 kHz, 0,5 s) im Repo.
/// Jede Änderung an Engine, Shapes oder Effekten, die den Klang dieser Presets verändert, fällt hier auf.
/// Gewollte Änderungen: Tests mit PF_UPDATE_GOLDEN=1 laufen lassen, die neuen WAVs prüfen (anhören/ansehen) und einchecken.
/// </summary>
public class GoldenTests(ITestOutputHelper output)
{
    private const int Rate = 24000;
    private const double Seconds = 0.5;

    // Größte erlaubte Abweichung je Sample. Deckt Rundung (16 Bit) und Unterschiede der Mathe-Bibliotheken
    // zwischen Windows und Linux ab (Math.Pow/Exp in Formeln), ist aber viel kleiner als jede hörbare Änderung.
    private const double MaxDeviation = 1e-3;

    public static TheoryData<string> Cases() =>
    [
        "presets/01-pulsierendes-herz.pfpreset",
        "presets/04-lissajous-blume.pfpreset",
        "presets/07-morph-kreis-quadrat-dreieck.pfpreset",
        "presets/08-tunnel.pfpreset",
        "presets/13-rotierender-wuerfel.pfpreset",
        "presets/17-hello-world.pfpreset",
        "presets/19-bass-drone.pfpreset",
        "demos/Demo 1 – Sternenmelodie.pfproj",
    ];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Rendering_matches_the_reference(string source)
    {
        var root = LocalizationKeys.RepoRoot();
        var path = Path.Combine(root, source);
        var doc = path.EndsWith(PresetSerializer.Extension, StringComparison.Ordinal)
            ? PresetSerializer.LoadFile(path).Project!
            : ProjectSerializer.LoadFile(path);

        var renderer = new ProjectRenderer(doc, Rate) { ClockStart = 12 * 3600 };
        var actual = new List<float>();
        renderer.RenderTo(Seconds, s => actual.AddRange(s.ToArray()));

        var golden = Path.Combine(root, "tests", "PhosphorForge.Tests", "Golden", Path.GetFileNameWithoutExtension(source) + ".wav");
        if (Environment.GetEnvironmentVariable("PF_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(golden)!);
            using var file = File.Create(golden);
            using var writer = new WavWriter(file, Rate, SampleFormat.Pcm16);
            writer.Write(actual.ToArray());
            output.WriteLine($"Referenz neu geschrieben: {golden}");
            return;
        }

        File.Exists(golden).Should().BeTrue($"Referenz fehlt: {golden} – einmal mit PF_UPDATE_GOLDEN=1 erzeugen");
        var reference = WavReader.Read(File.ReadAllBytes(golden));
        reference.SampleRate.Should().Be(Rate);
        reference.Interleaved.Length.Should().Be(actual.Count);

        double worst = 0, sum = 0;
        var worstAt = 0;
        for (var i = 0; i < actual.Count; i++)
        {
            var d = Math.Abs(actual[i] - reference.Interleaved[i]);
            sum += d * d;
            if (d > worst)
            {
                worst = d;
                worstAt = i;
            }
        }

        output.WriteLine($"größte Abweichung {worst:0.000000} bei Sample {worstAt / 2} ({(worstAt % 2 == 0 ? "X" : "Y")}), RMS {Math.Sqrt(sum / actual.Count):0.0000000}");
        worst.Should().BeLessThan(MaxDeviation, $"Sample {worstAt / 2} weicht von der Referenz ab");
    }
}
