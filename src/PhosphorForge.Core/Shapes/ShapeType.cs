using PhosphorForge.Core.Localization;
using PhosphorForge.Core.Geometry;

namespace PhosphorForge.Core.Shapes;

/// <summary>Ein Shape-Typ: Parameterliste und Erzeugung der Pfade in Shape-Koordinaten (etwa −1 … 1).</summary>
public abstract class ShapeType
{
    public abstract string Id { get; }

    public abstract string DisplayName { get; }

    /// <summary>Name in der eingestellten Sprache.</summary>
    public string Title => L.T(DisplayName);

    public virtual string Category => "Primitive";

    /// <summary>Typ-spezifische Zahlenparameter (ohne die gemeinsamen Transform-Parameter).</summary>
    public virtual IReadOnlyList<ParamDescriptor> Params => [];

    public virtual IReadOnlyList<TextParamDescriptor> TextParams => [];

    /// <summary>
    /// Optional: liefert einen live berechneten Abschnitt (z. B. Laufschrift), statt die Shape vorab zu tabellieren.
    /// null = normale, statische Verarbeitung über <see cref="Build"/>.
    /// </summary>
    public virtual ScenePart? CreateLivePart(ShapeDefinition shape, Geometry.TimelineOptions timeline, System.Numerics.Matrix3x2 transform) => null;

    /// <summary>Erzeugt die Pfade. Darf bei ungültigen Werten nie werfen, sondern liefert dann eine leere Menge.</summary>
    public abstract PathSet Build(ShapeDefinition shape);

    /// <summary>Gemeinsame + typ-spezifische Parameter.</summary>
    public IEnumerable<ParamDescriptor> AllParams => Params.Concat(CommonParams.All);
}

/// <summary>Verzeichnis aller Shape-Typen.</summary>
public static class ShapeRegistry
{
    private static readonly Dictionary<string, ShapeType> Types = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<(string, string), ParamDescriptor> ParamLookup = [];

    static ShapeRegistry()
    {
        foreach (var t in Primitives.All)
        {
            Register(t);
        }

        Register(new FormulaShapeType());
        Register(new Text.TextShapeType());
        Register(new Import.SvgShapeType());
        Register(new Import.FreehandShapeType());
        Register(new Meshes.BuiltinMeshShapeType());
        Register(new Meshes.ObjMeshShapeType());
    }

    public static IEnumerable<ShapeType> All => Types.Values;

    public static void Register(ShapeType type)
    {
        Types[type.Id] = type;
        foreach (var p in type.AllParams)
        {
            ParamLookup[(type.Id.ToLowerInvariant(), p.Key)] = p;
        }
    }

    public static ShapeType Get(string id) =>
        Types.TryGetValue(id, out var t) ? t : throw new KeyNotFoundException($"Unbekannter Shape-Typ „{id}“.");

    public static bool TryGet(string id, out ShapeType type) => Types.TryGetValue(id, out type!);

    public static ParamDescriptor? FindParam(string typeId, string key) =>
        ParamLookup.TryGetValue((typeId.ToLowerInvariant(), key), out var p) ? p : null;

    /// <summary>Neue Shape mit Standardwerten.</summary>
    public static ShapeDefinition Create(string typeId, string? name = null)
    {
        var type = Get(typeId);
        return new ShapeDefinition { TypeId = type.Id, Name = name ?? type.Title };
    }
}
