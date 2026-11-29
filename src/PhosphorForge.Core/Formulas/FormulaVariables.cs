namespace PhosphorForge.Core.Formulas;

/// <summary>
/// Feste Slots der Formelvariablen. Formeln lesen aus einem vorab allokierten double-Array,
/// das der Audio-Thread pro Sample aktualisiert (keine Allokation, kein Dictionary-Lookup).
/// </summary>
public static class FormulaVariables
{
    public const int T = 0;
    public const int Time = 1;
    public const int Freq = 2;
    public const int Note = 3;
    public const int Velocity = 4;
    public const int Lfo1 = 5; // lfo1..lfo4 = 5..8
    public const int Env = 9;
    public const int Macro1 = 10; // macro1..macro8 = 10..17

    /// <summary>Ortszeit in Sekunden seit Mitternacht (für Uhren).</summary>
    public const int Clock = 18;
    public const int Count = 19;

    /// <summary>Name → Slot (Groß-/Kleinschreibung egal).</summary>
    public static IReadOnlyDictionary<string, int> Slots { get; } = BuildSlots();

    /// <summary>Slots, die sich unabhängig von t ändern (Formel ist dann „dynamisch“).</summary>
    public static bool IsTimeVarying(int slot) => slot != T;

    private static Dictionary<string, int> BuildSlots()
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["t"] = T,
            ["time"] = Time,
            ["freq"] = Freq,
            ["note"] = Note,
            ["velocity"] = Velocity,
            ["env"] = Env,
            ["clock"] = Clock,
        };
        for (var i = 0; i < 4; i++)
        {
            d[$"lfo{i + 1}"] = Lfo1 + i;
        }

        for (var i = 0; i < 8; i++)
        {
            d[$"macro{i + 1}"] = Macro1 + i;
        }

        return d;
    }
}
