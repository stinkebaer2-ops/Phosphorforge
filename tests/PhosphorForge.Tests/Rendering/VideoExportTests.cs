using System.Text;
using PhosphorForge.Core.Project;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Rendering;
using PhosphorForge.Rendering.Video;

namespace PhosphorForge.Tests.Rendering;

public class VideoExportTests
{
    private static ProjectDocument Project()
    {
        var doc = new ProjectDocument();
        doc.Scene.Shapes.Add(ShapeRegistry.Create("star"));
        return doc;
    }

    [Fact]
    public void Exports_an_mp4_with_ffmpeg_when_available()
    {
        // ffmpeg ist nicht überall installiert: ohne ffmpeg gibt es hier nichts zu prüfen.
        if (FfmpegLocator.Find(null) is not { } ffmpeg)
        {
            return;
        }

        var dir = Directory.CreateTempSubdirectory("pf-video-");
        try
        {
            var path = Path.Combine(dir.FullName, "clip.mp4");
            var reports = new List<double>();
            VideoExporter.Export(Project(), null, LookMapper.ToSettings(new LookSettings { LookId = "amber" }), path,
                new VideoExportOptions(160, 90, 12, 48000, 0.5, ffmpeg), new Recorder(reports));
            var bytes = File.ReadAllBytes(path);
            bytes.Length.Should().BeGreaterThan(1000);
            Encoding.ASCII.GetString(bytes, 4, 4).Should().Be("ftyp");
            reports[^1].Should().Be(1);
            Directory.GetFiles(dir.FullName).Should().ContainSingle(); // keine Zwischendateien
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Invalid_options_and_missing_ffmpeg_are_rejected()
    {
        var look = LookMapper.ToSettings(new LookSettings());
        var odd = () => VideoExporter.Export(Project(), null, look, "x.mp4", new VideoExportOptions(161, 90, 30, 48000, 1, "ffmpeg"));
        odd.Should().Throw<ArgumentOutOfRangeException>();
        var missing = () => VideoExporter.Export(Project(), null, look, "x.mp4", new VideoExportOptions(160, 90, 30, 48000, 1, "/gibt/es/nicht/ffmpeg"));
        missing.Should().Throw<FileNotFoundException>();
    }

    [Fact]
    public void Look_mapper_resolves_builtin_and_custom_colors()
    {
        LookMapper.Resolve("amber", "").Should().Be(PhosphorLook.Amber);
        LookMapper.Resolve("custom", "#102030").Id.Should().Be("custom");
        LookMapper.Resolve("unbekannt", "").Should().Be(PhosphorLook.ClassicGreen);
        LookMapper.TryParseColor("zz", out _, out _, out _).Should().BeFalse();
    }

    private sealed class Recorder(List<double> list) : IProgress<double>
    {
        public void Report(double value) => list.Add(value);
    }
}
