using System.Diagnostics;
using PhosphorForge.Core.Effects;
using PhosphorForge.Core.Modulation;
using PhosphorForge.Core.Project;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Timeline;

namespace PhosphorForge.Core.Rendering;

/// <summary>Ergebnis eines Lasttests. Last = Rechenzeit / Abspielzeit des Blocks (1 = 100 %).</summary>
public sealed record EngineBenchmarkResult(
    int SampleRate,
    int BlockSize,
    int Blocks,
    double MeanLoad,
    double P999Load,
    double MaxLoad,
    int OverloadedBlocks,
    long AllocatedBytes)
{
    public override string ToString() =>
        $"{SampleRate} Hz, Block {BlockSize}: Mittel {MeanLoad * 100:0.0} %, 99,9 % {P999Load * 100:0.0} %, Max {MaxLoad * 100:0.0} %, "
        + $"Blöcke über 100 %: {OverloadedBlocks} von {Blocks}, Speicher im Audio-Pfad: {AllocatedBytes} Byte";
}

/// <summary>
/// Lasttest für die Signal-Engine, wie ihn die Spezifikation fordert: 8 Stimmen und 10 Effekte bei 96 kHz,
/// 256 Samples je Block. Läuft offline (so schnell wie möglich) und misst jeden Block einzeln.
/// </summary>
public static class EngineBenchmark
{
    /// <summary>Ziel der Spezifikation: durchschnittlich unter 15 % eines Kerns.</summary>
    public const double TargetLoad = 0.15;

    /// <summary>Anspruchsvolles Testprojekt: 3D-Torus, Text, Formel, 8 gehaltene Noten, alle 10 Effektarten, Modulation.</summary>
    public static ProjectDocument StressProject()
    {
        var doc = new ProjectDocument();
        var cube = ShapeRegistry.Create("mesh", "Torus");
        cube.Set("model", 6);
        cube.Set("spinX", 20);
        cube.Set("spinY", 30);
        cube.Effects.Add(Effect("spin", ("speed", 40)));
        cube.Effects.Add(Effect("twist", ("amount", 90), ("speed", 0.5)));
        cube.Effects.Add(Effect("wave", ("amount", 0.05), ("frequency", 4)));
        var text = ShapeRegistry.Create("text", "Text");
        text.SetText("text", "STRESS");
        text.Effects.Add(Effect("kaleido", ("copies", 4)));
        text.Effects.Add(Effect("mirror", ("mode", 4)));
        text.Effects.Add(Effect("quantize", ("steps", 64), ("mix", 0.5)));
        var formula = ShapeRegistry.Create("formula", "Formel");
        formula.SetText(FormulaShapeType.XKey, "sin(tau*t*3 + time) * (0.5 + 0.3*lfo1)");
        formula.SetText(FormulaShapeType.YKey, "cos(tau*t*2) * sin(tau*t*5 + macro1) * 0.8");
        formula.Effects.Add(Effect("saturate", ("drive", 4)));
        formula.Effects.Add(Effect("jitter", ("amount", 0.01)));
        doc.Scene.Shapes.AddRange([cube, text, formula]);
        doc.MasterEffects.Add(Effect("lowpass", ("cutoff", 6000)));
        doc.MasterEffects.Add(Effect("echo", ("time", 200), ("feedback", 0.4), ("mix", 0.2)));

        for (var i = 0; i < 4; i++)
        {
            doc.Modulation.Lfos.Add(new LfoSettings { Shape = LfoShape.Sine, Rate = 0.5 + i, Bipolar = true });
        }

        for (var i = 0; i < 8; i++)
        {
            doc.Modulation.Macros.Add(new MacroSettings { Name = $"Makro {i + 1}", Value = 0.3 });
        }

        doc.Modulation.Routes.Add(new RouteSettings { Source = ModSource.Lfo1, Engine = EngineModTarget.Rotation, Amount = 0.2 });
        doc.Modulation.Routes.Add(new RouteSettings { Source = ModSource.Lfo2, ShapeId = cube.Id, Key = CommonParams.ScaleX, Amount = 0.1 });

        doc.Synth.Drone = false;
        doc.Synth.VoiceLimit = 8;
        doc.Timeline.Bpm = 120;
        doc.Timeline.LengthBeats = 1000;
        foreach (var note in new[] { 36, 43, 48, 52, 55, 60, 64, 67 })
        {
            doc.Timeline.Notes.Add(new NoteEvent { Start = 0, Length = 999, Note = note, Velocity = 0.8 });
        }

        return doc;
    }

    /// <summary>Rendert <paramref name="seconds"/> Sekunden in Blöcken und misst Zeit und Speicherbedarf je Block.</summary>
    public static EngineBenchmarkResult Run(ProjectDocument doc, int sampleRate = 96000, int blockSize = 256, double seconds = 5, double warmupSeconds = 0.5)
    {
        var renderer = new ProjectRenderer(doc, sampleRate) { ClockStart = 0 };
        var block = new float[blockSize * 2];
        for (var f = 0; f < warmupSeconds * sampleRate; f += blockSize)
        {
            renderer.Render(block);
        }

        var blocks = (int)Math.Ceiling(seconds * sampleRate / blockSize);
        var budgetTicks = Stopwatch.Frequency * (double)blockSize / sampleRate;
        var loads = new double[blocks];
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < blocks; i++)
        {
            var start = Stopwatch.GetTimestamp();
            renderer.Render(block);
            loads[i] = (Stopwatch.GetTimestamp() - start) / budgetTicks;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        var sorted = loads.Order().ToArray();
        return new EngineBenchmarkResult(
            sampleRate,
            blockSize,
            blocks,
            loads.Average(),
            sorted[Math.Min(blocks - 1, (int)(blocks * 0.999))],
            sorted[^1],
            loads.Count(l => l > 1),
            allocated);
    }

    private static EffectDefinition Effect(string type, params (string Key, double Value)[] values)
    {
        var e = new EffectDefinition { TypeId = type };
        foreach (var (k, v) in values)
        {
            e.Set(k, v);
        }

        return e;
    }
}
