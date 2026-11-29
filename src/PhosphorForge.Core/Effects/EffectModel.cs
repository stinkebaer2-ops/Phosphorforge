using PhosphorForge.Core.Localization;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Shapes;

namespace PhosphorForge.Core.Effects;

/// <summary>Ein Effekt in einer Kette: Typ, Bypass und Parameterwerte. Reines Datenobjekt (serialisierbar).</summary>
public sealed class EffectDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string TypeId { get; set; } = "spin";

    public bool Bypass { get; set; }

    public Dictionary<string, double> Values { get; set; } = new(StringComparer.Ordinal);

    [System.Text.Json.Serialization.JsonIgnore]
    public EffectType Type => EffectRegistry.Get(TypeId);

    public double Get(string key)
    {
        var d = Type.Params.FirstOrDefault(p => p.Key == key) ?? throw new KeyNotFoundException($"Effekt {TypeId} hat keinen Parameter „{key}“.");
        return Values.TryGetValue(key, out var v) ? d.Clamp(v) : d.Default;
    }

    public float GetF(string key) => (float)Get(key);

    public int GetI(string key) => (int)Math.Round(Get(key));

    public void Set(string key, double value)
    {
        var d = Type.Params.FirstOrDefault(p => p.Key == key) ?? throw new KeyNotFoundException($"Effekt {TypeId} hat keinen Parameter „{key}“.");
        Values[key] = d.Clamp(value);
    }

    public EffectDefinition Clone(bool keepId = false) => new()
    {
        Id = keepId ? Id : Guid.NewGuid(),
        TypeId = TypeId,
        Bypass = Bypass,
        Values = new Dictionary<string, double>(Values, StringComparer.Ordinal),
    };
}

/// <summary>Beschreibung eines Effekttyps.</summary>
public abstract class EffectType
{
    public abstract string Id { get; }

    public abstract string DisplayName { get; }

    public abstract string Description { get; }

    /// <summary>Name in der eingestellten Sprache.</summary>
    public string Title => L.T(DisplayName);

    public string DescriptionText => L.T(Description);

    public abstract IReadOnlyList<ParamDescriptor> Params { get; }

    /// <summary>In der Kette einer Shape erlaubt (zustandslose Effekte).</summary>
    public virtual bool ForShapes => true;

    /// <summary>In der Master-Kette erlaubt.</summary>
    public virtual bool ForMaster => true;

    /// <param name="sampleRate">Rate, mit der <see cref="EffectProcessor.Process"/> aufgerufen wird.</param>
    public abstract EffectProcessor Create(EffectDefinition definition, double sampleRate);
}

/// <summary>
/// Laufzeit-Instanz eines Effekts im Audio-Thread. <see cref="Process"/> darf weder allokieren noch werfen.
/// Koordinaten: bei Shape-Effekten relativ zum Shape-Mittelpunkt, beim Master relativ zur Bildmitte.
/// </summary>
public abstract class EffectProcessor
{
    public Guid DefinitionId { get; internal set; }

    /// <summary>true = verteilt die Zeichenphase auf mehrere Kopien (Kaleidoskop).</summary>
    public virtual bool RemapsPhase => false;

    /// <summary>Phase umrechnen; <paramref name="copy"/> = welche Kopie gerade gezeichnet wird.</summary>
    public virtual double RemapPhase(double u, out int copy)
    {
        copy = 0;
        return u;
    }

    public abstract void Process(ref float x, ref float y, int copy, ref readonly SampleContext context);

    /// <summary>Zustand (Filter, Puffer) vom Vorgänger übernehmen, damit Reglerbewegungen nicht knacken.</summary>
    public virtual void AdoptState(EffectProcessor previous)
    {
    }
}

/// <summary>Kompilierte, unveränderliche Effektkette.</summary>
public sealed class EffectChain
{
    public static EffectChain Empty { get; } = new([]);

    private readonly EffectProcessor[] _fx;
    private readonly int _remapIndex;

    public EffectChain(EffectProcessor[] processors)
    {
        _fx = processors;
        _remapIndex = Array.FindIndex(processors, p => p.RemapsPhase);
    }

    public bool IsEmpty => _fx.Length == 0;

    public int Count => _fx.Length;

    /// <summary>Kette aus Definitionen bauen (Bypass und an dieser Stelle nicht erlaubte Effekte entfallen).</summary>
    public static EffectChain Create(IEnumerable<EffectDefinition>? definitions, double sampleRate, bool master)
    {
        if (definitions is null)
        {
            return Empty;
        }

        var list = new List<EffectProcessor>();
        foreach (var d in definitions)
        {
            if (d.Bypass || !EffectRegistry.TryGet(d.TypeId, out var type) || (master ? !type.ForMaster : !type.ForShapes))
            {
                continue;
            }

            var p = type.Create(d, sampleRate);
            p.DefinitionId = d.Id;
            list.Add(p);
        }

        return list.Count == 0 ? Empty : new EffectChain([.. list]);
    }

    /// <summary>Phase für die Abtastung umrechnen (nur der erste Kaleidoskop-Effekt wirkt).</summary>
    public double RemapPhase(double u, out int copy)
    {
        if (_remapIndex < 0)
        {
            copy = 0;
            return u;
        }

        return _fx[_remapIndex].RemapPhase(u, out copy);
    }

    public void Process(ref float x, ref float y, int copy, ref readonly SampleContext context)
    {
        var fx = _fx;
        for (var i = 0; i < fx.Length; i++)
        {
            fx[i].Process(ref x, ref y, i == _remapIndex ? copy : 0, in context);
        }
    }

    /// <summary>Zustände gleicher Effekte (gleiche Id) aus der vorherigen Kette übernehmen. Audio-Thread, allokationsfrei.</summary>
    public void AdoptState(EffectChain previous)
    {
        foreach (var p in _fx)
        {
            foreach (var old in previous._fx)
            {
                if (old.DefinitionId == p.DefinitionId && old.GetType() == p.GetType())
                {
                    p.AdoptState(old);
                    break;
                }
            }
        }
    }
}

/// <summary>Verzeichnis aller Effekttypen.</summary>
public static class EffectRegistry
{
    private static readonly Dictionary<string, EffectType> Types = new(StringComparer.OrdinalIgnoreCase);

    static EffectRegistry()
    {
        foreach (var t in BuiltinEffects.All)
        {
            Types[t.Id] = t;
        }
    }

    public static IEnumerable<EffectType> All => Types.Values;

    public static EffectType Get(string id) =>
        Types.TryGetValue(id, out var t) ? t : throw new KeyNotFoundException($"Unbekannter Effekt „{id}“.");

    public static bool TryGet(string id, out EffectType type) => Types.TryGetValue(id, out type!);

    public static EffectDefinition Create(string id)
    {
        var type = Get(id);
        var d = new EffectDefinition { TypeId = type.Id };
        foreach (var p in type.Params)
        {
            d.Values[p.Key] = p.Default;
        }

        return d;
    }
}
