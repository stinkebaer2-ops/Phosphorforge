using System.IO.Compression;
using System.Text.Json.Nodes;
using PhosphorForge.Core.Effects;
using PhosphorForge.Core.Import;
using PhosphorForge.Core.Modulation;
using PhosphorForge.Core.Project;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Timeline;

namespace PhosphorForge.Tests.Core;

public class ProjectTests
{
    private static ProjectDocument SampleProject()
    {
        var doc = new ProjectDocument { Name = "Test" };
        var star = ShapeRegistry.Create("star", "Stern");
        star.Set("points", 7);
        star.Effects.Add(EffectRegistry.Create("spin"));
        var svg = ShapeRegistry.Create("svg", "Logo");
        svg.SetText(SvgShapeType.SvgKey, "<svg viewBox='0 0 10 10'>" + string.Concat(Enumerable.Repeat("<path d='M0 0 L10 10'/>", 40)) + "</svg>");
        svg.SetText(SvgShapeType.SourceNameKey, "logo.svg");
        var formula = ShapeRegistry.Create("formula", "Formel");
        doc.Scene.Shapes.AddRange([star, svg, formula]);
        doc.Scene.Render.BlankingSpeed = 3.5;
        doc.Signal.Frequency = 82.4;
        doc.Signal.SwapXY = true;
        doc.Synth.AttackMs = 42;
        doc.Synth.Unison = 3;
        doc.Modulation.Lfos.Add(new LfoSettings { Shape = LfoShape.SmoothRandom, Rate = 0.25, Phase = 0.5, Bipolar = false });
        doc.Modulation.Macros.Add(new MacroSettings { Name = "Wucht", Value = 0.7 });
        doc.Modulation.Routes.Add(new RouteSettings { Source = ModSource.Lfo1, Engine = EngineModTarget.Rotation, Amount = 0.3 });
        doc.Modulation.Routes.Add(new RouteSettings { Source = ModSource.Macro1, ShapeId = star.Id, Key = "points", Amount = -0.5 });
        doc.Modulation.MidiMappings.Add(new MidiMappingSettings { Controller = 21, Target = "audio", Property = "Volume", Max = 1, Name = "Lautstärke" });
        doc.MasterEffects.Add(EffectRegistry.Create("echo"));
        doc.Look.LookId = "amber";
        doc.Look.Crt = true;
        doc.Timeline.Bpm = 97;
        doc.Timeline.Notes.Add(new NoteEvent { Start = 1.5, Length = 0.5, Note = 64, Velocity = 0.6 });
        doc.Timeline.Lanes.Add(new AutomationLane
        {
            Kind = AutomationTargetKind.ShapeParam,
            ShapeId = star.Id,
            Key = "points",
            Points = [new() { Beat = 0, Value = 0.1, Curve = AutomationCurve.Ease }, new() { Beat = 8, Value = 0.9 }],
        });
        return doc;
    }

    [Fact]
    public void Save_and_load_round_trips_everything()
    {
        var doc = SampleProject();
        var bytes = ProjectSerializer.SaveToBytes(doc);
        var warnings = new List<string>();
        var loaded = ProjectSerializer.Load(new MemoryStream(bytes), warnings);

        warnings.Should().BeEmpty();
        ProjectSerializer.ToJson(loaded).Should().Be(ProjectSerializer.ToJson(doc));
        loaded.Scene.Shapes[0].Get("points").Should().Be(7);
        loaded.Timeline.Lanes[0].Points[0].Curve.Should().Be(AutomationCurve.Ease);
        loaded.Modulation.Routes[0].Engine.Should().Be(EngineModTarget.Rotation);
        loaded.Modulation.Routes[1].Engine.Should().BeNull();
    }

    [Fact]
    public void Large_data_is_stored_as_assets_next_to_the_json()
    {
        var doc = SampleProject();
        using var zip = new ZipArchive(new MemoryStream(ProjectSerializer.SaveToBytes(doc)));
        var assets = zip.Entries.Where(e => e.FullName.StartsWith(ProjectSerializer.AssetFolder, StringComparison.Ordinal)).ToList();
        assets.Should().ContainSingle(); // nur der große SVG-Inhalt, der kurze Dateiname bleibt im JSON
        using var reader = new StreamReader(zip.GetEntry(ProjectSerializer.ProjectEntry)!.Open());
        var json = reader.ReadToEnd();
        json.Should().NotContain("<path").And.Contain("logo.svg").And.Contain("\"formatVersion\": 1");
    }

    [Fact]
    public void Unknown_types_are_skipped_with_a_warning()
    {
        var doc = SampleProject();
        var root = JsonNode.Parse(ProjectSerializer.ToJson(doc))!.AsObject();
        root["scene"]!["shapes"]![0]!["typeId"] = "hologram";
        root["masterEffects"]![0]!["typeId"] = "kaleido"; // nur für Shapes erlaubt
        var warnings = new List<string>();
        var loaded = ProjectSerializer.FromJson(root.ToJsonString(), warnings);
        loaded.Scene.Shapes.Should().HaveCount(2);
        loaded.MasterEffects.Should().BeEmpty();
        warnings.Should().HaveCount(2);
    }

    [Fact]
    public void Missing_sections_get_defaults()
    {
        var loaded = ProjectSerializer.FromJson("""{"formatVersion":1,"name":"Leer","scene":null,"timeline":{"notes":null}}""");
        loaded.Scene.Shapes.Should().BeEmpty();
        loaded.Timeline.Notes.Should().BeEmpty();
        loaded.Synth.VoiceLimit.Should().Be(8);
    }

    [Fact]
    public void Broken_or_newer_files_give_clear_errors()
    {
        var notZip = () => ProjectSerializer.Load(new MemoryStream([1, 2, 3, 4]));
        notZip.Should().Throw<InvalidDataException>().WithMessage("*kein gültiges ZIP*");

        var newer = () => ProjectSerializer.FromJson("""{"formatVersion":99}""");
        newer.Should().Throw<InvalidDataException>().WithMessage("*neueren*");

        var broken = () => ProjectSerializer.FromJson("{ nope");
        broken.Should().Throw<InvalidDataException>();

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("other.txt");
        }

        var noProject = () => ProjectSerializer.Load(new MemoryStream(ms.ToArray()));
        noProject.Should().Throw<InvalidDataException>().WithMessage("*project.json*");
    }

    [Fact]
    public void Migrations_run_in_order_up_to_the_target_version()
    {
        var root = new JsonObject { ["formatVersion"] = 1, ["log"] = "" };
        var steps = new Dictionary<int, Action<JsonObject>>
        {
            [1] = r => r["log"] = r["log"]!.GetValue<string>() + "a",
            [2] = r => r["log"] = r["log"]!.GetValue<string>() + "b",
        };
        ProjectMigrations.Apply(root, steps, 3);
        root["log"]!.GetValue<string>().Should().Be("ab");
        ProjectMigrations.ReadVersion(root).Should().Be(3);

        var gap = () => ProjectMigrations.Apply(new JsonObject { ["formatVersion"] = 1 }, new Dictionary<int, Action<JsonObject>>(), 2);
        gap.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Save_file_replaces_atomically()
    {
        var dir = Directory.CreateTempSubdirectory("pf-proj-");
        try
        {
            var path = Path.Combine(dir.FullName, "a.pfproj");
            ProjectSerializer.SaveFile(SampleProject(), path);
            var doc = SampleProject();
            doc.Name = "Zweiter Stand";
            ProjectSerializer.SaveFile(doc, path);
            ProjectSerializer.LoadFile(path).Name.Should().Be("Zweiter Stand");
            Directory.GetFiles(dir.FullName).Should().ContainSingle(); // keine Zwischendateien übrig
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Change_description_names_the_shape()
    {
        var a = SampleProject();
        var before = ProjectSerializer.ToJson(a);
        a.Scene.Shapes[0].Set("points", 9);
        ProjectChange.Describe(before, ProjectSerializer.ToJson(a)).Should().Be("„Stern“ geändert");

        var b = ProjectSerializer.FromJson(before);
        b.Scene.Shapes.RemoveAt(1);
        ProjectChange.Describe(before, ProjectSerializer.ToJson(b)).Should().Be("„Logo“ gelöscht");

        var c = ProjectSerializer.FromJson(before);
        c.Synth.ReleaseMs = 1000;
        ProjectChange.Describe(before, ProjectSerializer.ToJson(c)).Should().Be("Synth");
    }
}

public class PresetTests
{
    [Fact]
    public void Shape_and_scene_presets_round_trip()
    {
        var shape = ShapeRegistry.Create("heart", "Herz");
        shape.Set(CommonParams.Rotation, 15);
        var preset = new PresetDocument { Kind = PresetKind.Shape, Name = "Herz", Category = "Formen", Tags = ["liebe"], Shape = shape };
        var back = PresetSerializer.FromJson(PresetSerializer.ToJson(preset));
        back.Shape!.Get(CommonParams.Rotation).Should().Be(15);
        back.Tags.Should().Equal("liebe");

        var project = new ProjectDocument();
        project.Scene.Shapes.Add(shape);
        project.Synth.GlideMs = 80;
        var scene = new PresetDocument { Kind = PresetKind.Scene, Name = "Ganzer Klang", Project = project };
        var sceneBack = PresetSerializer.FromJson(PresetSerializer.ToJson(scene));
        sceneBack.Project!.Synth.GlideMs.Should().Be(80);
        sceneBack.Category.Should().Be("Eigene");
    }

    [Fact]
    public void Broken_presets_are_rejected()
    {
        var empty = () => PresetSerializer.FromJson("""{"kind":"Shape","name":"x"}""");
        empty.Should().Throw<InvalidDataException>();
        var unknown = () => PresetSerializer.FromJson("""{"kind":"Shape","shape":{"typeId":"nope"}}""");
        unknown.Should().Throw<InvalidDataException>();
        var newer = () => PresetSerializer.FromJson("""{"formatVersion":5,"kind":"Shape"}""");
        newer.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Scan_reads_headers_sorts_and_skips_broken_files()
    {
        var root = Directory.CreateTempSubdirectory("pf-presets-");
        try
        {
            var builtIn = Directory.CreateDirectory(Path.Combine(root.FullName, "builtin")).FullName;
            var user = Directory.CreateDirectory(Path.Combine(root.FullName, "user")).FullName;
            PresetSerializer.SaveFile(new PresetDocument { Kind = PresetKind.Shape, Name = "Zebra", Category = "Formen", Shape = ShapeRegistry.Create("circle") }, Path.Combine(builtIn, "z.pfpreset"));
            PresetSerializer.SaveFile(new PresetDocument { Kind = PresetKind.Scene, Name = "Atmender Torus", Category = "3D", Tags = ["mesh"], Project = new ProjectDocument() }, Path.Combine(builtIn, "t.pfpreset"));
            PresetSerializer.SaveFile(new PresetDocument { Kind = PresetKind.Shape, Name = "Apfel", Category = "Formen", Shape = ShapeRegistry.Create("circle") }, Path.Combine(user, "a.pfpreset"));
            File.WriteAllText(Path.Combine(user, "kaputt.pfpreset"), "{ nicht json");

            var list = PresetSerializer.Scan(builtIn, user);
            list.Select(p => p.Name).Should().Equal("Atmender Torus", "Apfel", "Zebra");
            list[0].Kind.Should().Be(PresetKind.Scene);
            list[0].IsBuiltIn.Should().BeTrue();
            list[1].Key.Should().Be("user:a.pfpreset");

            list[0].Matches("mesh").Should().BeTrue();
            list[0].Matches("torus 3d").Should().BeTrue();
            list[0].Matches("torus würfel").Should().BeFalse();
            PresetSerializer.Scan(Path.Combine(root.FullName, "fehlt"), null).Should().BeEmpty();
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Unique_file_names_never_overwrite()
    {
        var dir = Directory.CreateTempSubdirectory("pf-names-");
        try
        {
            var first = PresetSerializer.UniqueFileName(dir.FullName, "Mein: Stern?");
            Path.GetFileName(first).Should().Be("Mein_ Stern_.pfpreset");
            File.WriteAllText(first, "{}");
            Path.GetFileName(PresetSerializer.UniqueFileName(dir.FullName, "Mein: Stern?")).Should().Be("Mein_ Stern_ (2).pfpreset");
            Path.GetFileName(PresetSerializer.UniqueFileName(dir.FullName, "   ")).Should().Be("Preset.pfpreset");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}

public class UndoTests
{
    private sealed class Counter
    {
        public string State { get; set; } = "a";
    }

    private static SnapshotCommand Change(Counter c, string to)
    {
        var cmd = new SnapshotCommand("x", c.State, to, s => c.State = s);
        return cmd;
    }

    [Fact]
    public void Undo_redo_and_new_change_clears_redo()
    {
        var c = new Counter();
        var undo = new UndoService();
        undo.Execute(Change(c, "b"));
        undo.Execute(Change(c, "c"));
        c.State.Should().Be("c");
        undo.Undo().Should().BeTrue();
        c.State.Should().Be("b");
        undo.Undo();
        c.State.Should().Be("a");
        undo.Undo().Should().BeFalse();
        undo.Redo();
        c.State.Should().Be("b");
        undo.CanRedo.Should().BeTrue();

        undo.Execute(Change(c, "d"));
        undo.CanRedo.Should().BeFalse();
        undo.Undo();
        c.State.Should().Be("b");
    }

    [Fact]
    public void History_is_limited_by_count_and_memory()
    {
        var c = new Counter();
        var byCount = new UndoService(maxEntries: 3);
        foreach (var s in new[] { "b", "c", "d", "e" })
        {
            byCount.Execute(Change(c, s));
        }

        byCount.UndoCount.Should().Be(3);
        while (byCount.Undo())
        {
        }

        c.State.Should().Be("b"); // der älteste Schritt (a → b) ist herausgefallen

        var byMemory = new UndoService(maxEntries: 100, maxBytes: 1000);
        var big = new string('x', 200);
        byMemory.Execute(Change(c, big));
        byMemory.Execute(Change(c, big + "y"));
        byMemory.Execute(Change(c, big + "z"));
        byMemory.UndoCount.Should().Be(1);
        byMemory.UndoDescription.Should().Be("x");
    }
}
