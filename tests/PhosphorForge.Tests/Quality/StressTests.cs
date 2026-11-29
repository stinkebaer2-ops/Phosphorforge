using PhosphorForge.Core.Effects;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Modulation;
using PhosphorForge.Core.Project;
using PhosphorForge.Core.Rendering;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Timeline;

namespace PhosphorForge.Tests.Quality;

/// <summary>Stresstests: Zufallsprojekte, Extremwerte, Befehlsfluten. Nichts davon darf abstürzen oder NaN/Übersteuerung liefern.</summary>
public class StressTests
{
    private static void ShouldBeHealthy(IReadOnlyList<float> s, float limit = 1.0001f) =>
        s.Should().OnlyContain(v => float.IsFinite(v) && Math.Abs(v) <= limit);

    private static List<float> Render(ProjectDocument doc, double seconds, int rate = 48000)
    {
        var r = new ProjectRenderer(doc, rate) { ClockStart = 0 };
        var output = new List<float>();
        r.RenderTo(seconds, s => output.AddRange(s.ToArray()));
        return output;
    }

    private static double Pick(Random rng, ParamDescriptor p) => rng.Next(4) switch
    {
        0 => p.Min,
        1 => p.Max,
        _ => p.Min + (rng.NextDouble() * (p.Max - p.Min)),
    };

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void Random_projects_with_extreme_values_stay_healthy(int seed)
    {
        var rng = new Random(seed);
        var shapeTypes = ShapeRegistry.All.ToArray();
        var effectTypes = EffectRegistry.All.ToArray();
        var doc = new ProjectDocument();
        for (var s = 0; s < 1 + rng.Next(4); s++)
        {
            var type = shapeTypes[rng.Next(shapeTypes.Length)];
            var shape = ShapeRegistry.Create(type.Id, type.DisplayName);
            foreach (var p in type.AllParams)
            {
                shape.Set(p.Key, Pick(rng, p));
            }

            for (var e = 0; e < rng.Next(4); e++)
            {
                var et = effectTypes[rng.Next(effectTypes.Length)];
                var fx = new EffectDefinition { TypeId = et.Id };
                foreach (var p in et.Params)
                {
                    fx.Set(p.Key, Pick(rng, p));
                }

                shape.Effects.Add(fx);
            }

            doc.Scene.Shapes.Add(shape);
        }

        doc.Signal.Frequency = rng.Next(3) switch { 0 => 1, 1 => 20000, _ => 20 + (rng.NextDouble() * 2000) };
        doc.Signal.Volume = 1;
        doc.Signal.ShapeSize = rng.NextDouble() * 2;
        doc.Signal.Oversampling = new[] { 1, 2, 4 }[rng.Next(3)];
        doc.Synth.Unison = 1 + rng.Next(4);
        doc.Synth.TimeSlice = rng.Next(2) == 0;
        for (var i = 0; i < 4; i++)
        {
            doc.Modulation.Lfos.Add(new LfoSettings { Shape = (LfoShape)rng.Next(Enum.GetValues<LfoShape>().Length), Rate = rng.NextDouble() * 50, Bipolar = true });
        }

        for (var i = 0; i < 8; i++)
        {
            doc.Modulation.Macros.Add(new MacroSettings { Name = $"M{i}", Value = rng.NextDouble() });
        }

        foreach (var target in Enum.GetValues<EngineModTarget>())
        {
            doc.Modulation.Routes.Add(new RouteSettings { Source = ModSource.Lfo1 + rng.Next(4), Engine = target, Amount = (rng.NextDouble() * 2) - 1 });
        }

        doc.Synth.Drone = rng.Next(2) == 0;
        doc.Timeline.Bpm = 240;
        for (var n = 0; n < 12; n++)
        {
            doc.Timeline.Notes.Add(new NoteEvent { Start = rng.NextDouble() * 2, Length = rng.NextDouble(), Note = rng.Next(128), Velocity = rng.NextDouble() });
        }

        ShouldBeHealthy(Render(doc, 0.6));
    }

    [Theory]
    [InlineData("1e308 * sin(t*tau)", "0/0")]
    [InlineData("1/(t-0.5)", "log(t-0.5)")]
    [InlineData("pow(-2, 0.5)", "sqrt(-1)")]
    [InlineData("exp(1000)", "-exp(1000)")]
    public void Formulas_returning_nan_or_infinity_do_not_poison_the_output(string x, string y)
    {
        var doc = new ProjectDocument();
        var shape = ShapeRegistry.Create("formula", "F");
        shape.SetText(FormulaShapeType.XKey, x + " + 0*time");
        shape.SetText(FormulaShapeType.YKey, y + " + 0*time");
        doc.Scene.Shapes.Add(shape);
        doc.Scene.Shapes.Add(ShapeRegistry.Create("circle", "Kreis"));
        doc.MasterEffects.Add(new EffectDefinition { TypeId = "echo" });
        doc.MasterEffects.Add(new EffectDefinition { TypeId = "lowpass" });
        var s = Render(doc, 0.3);
        ShouldBeHealthy(s);
        s.Skip(s.Count / 2).Should().Contain(v => Math.Abs(v) > 0.01f, "der Kreis muss trotz kaputter Formel weiterlaufen");
    }

    [Fact]
    public async Task Command_flood_from_several_threads_while_rendering()
    {
        var engine = new SignalEngine(48000);
        engine.SetScene(SceneCompiler.Compile(new Scene { Shapes = { ShapeRegistry.Create("star", "S") } }).Scene);
        var stop = 0;
        var writers = Enumerable.Range(0, 4).Select(t => Task.Run(() =>
        {
            var rng = new Random(t);
            var params_ = Enum.GetValues<EngineParam>();
            while (Volatile.Read(ref stop) == 0)
            {
                var cmd = rng.Next(4) switch
                {
                    0 => EngineCommand.NoteOn(rng.Next(128), rng.NextDouble()),
                    1 => EngineCommand.NoteOff(rng.Next(128)),
                    2 => EngineCommand.PitchBend((rng.NextDouble() * 2) - 1),
                    _ => EngineCommand.Set(params_[rng.Next(params_.Length)], (rng.NextDouble() * 4000) - 2000),
                };
                engine.Commands.TryEnqueue(cmd);
            }
        })).ToArray();

        var block = new float[512];
        var all = new List<float>();
        for (var i = 0; i < 400; i++)
        {
            engine.Render(block);
            all.AddRange(block);
        }

        Volatile.Write(ref stop, 1);
        await Task.WhenAll(writers);
        ShouldBeHealthy(all);
    }

    [Fact]
    public void Rapid_scene_and_master_changes_while_rendering()
    {
        var engine = new SignalEngine(48000);
        var ids = new[] { "circle", "star", "heart", "text", "mesh", "spiral" };
        var block = new float[256];
        var all = new List<float>();
        for (var i = 0; i < 300; i++)
        {
            engine.SetScene(SceneCompiler.Compile(new Scene { Shapes = { ShapeRegistry.Create(ids[i % ids.Length], "S") } }).Scene);
            if (i % 7 == 0)
            {
                engine.SetMasterEffects(EffectChain.Create([new EffectDefinition { TypeId = i % 2 == 0 ? "echo" : "lowpass" }], 48000, master: true));
            }

            engine.Render(block);
            all.AddRange(block);
        }

        ShouldBeHealthy(all);
    }
}
