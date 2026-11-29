using PhosphorForge.Core.Rendering;
using Xunit.Abstractions;

namespace PhosphorForge.Tests.Quality;

/// <summary>
/// Lasttest der Spezifikation: 8 Stimmen + 10 Effekte @ 96 kHz, 256 Samples Puffer. Läuft allein (keine parallelen
/// Tests), damit die Messung nicht verfälscht wird. Hardwareunabhängig geprüft wird: kein Speicherbedarf im
/// Audio-Pfad und kein Block über dem Zeitbudget. Die 15-%-Grenze gilt für einen Desktop-Rechner; für langsame,
/// geteilte Build-Maschinen gilt hier die doppelte Grenze (siehe DECISIONS D52). Das Ziel selbst prüft
/// „Hilfe → Leistungstest“ in der App auf dem echten Rechner.
/// </summary>
[Collection("Leistung")]
public class PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void Stress_project_runs_without_overloads_or_allocations()
    {
        var result = EngineBenchmark.Run(EngineBenchmark.StressProject(), 96000, 256, seconds: 5);
        output.WriteLine(result.ToString());

        result.AllocatedBytes.Should().Be(0, "der Audio-Pfad darf keinen Speicher anfordern (GC-Pausen = Aussetzer)");
        result.P999Load.Should().BeLessThan(1, "einzelne Blöcke dürfen das Zeitbudget nicht sprengen");
        result.MeanLoad.Should().BeLessThan(EngineBenchmark.TargetLoad * 2);
    }
}

[CollectionDefinition("Leistung", DisableParallelization = true)]
public class PerformanceCollection;
