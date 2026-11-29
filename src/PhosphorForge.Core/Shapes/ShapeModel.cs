using PhosphorForge.Core.Localization;
using System.Numerics;

namespace PhosphorForge.Core.Shapes;

/// <summary>Beschreibt einen numerischen Parameter (für Inspector, Modulation, Speichern).</summary>
public sealed record ParamDescriptor(
    string Key,
    string DisplayName,
    double Min,
    double Max,
    double Default,
    bool IsInteger = false,
    string Unit = "",
    string Group = "Form",
    IReadOnlyList<string>? Choices = null)
{
    /// <summary>Anzeigename in der eingestellten Sprache.</summary>
    public string Label => L.T(DisplayName);

    public string GroupTitle => L.T(Group);

    public IReadOnlyList<string>? ChoiceTitles => Choices?.Select(L.T).ToArray();

    public double Clamp(double v) => double.IsFinite(v) ? Math.Clamp(IsInteger ? Math.Round(v) : v, Min, Max) : Default;

    /// <summary>Auswahlparameter: ganzzahlig 0..Choices.Count-1, im Inspector als Liste.</summary>
    public static ParamDescriptor Choice(string key, string displayName, IReadOnlyList<string> choices, int defaultIndex = 0, string group = "Form") =>
        new(key, displayName, 0, choices.Count - 1, defaultIndex, IsInteger: true, Group: group, Choices: choices);
}

public enum TextParamKind
{
    Text,
    Formula,

    /// <summary>Eingebettete Daten (SVG-Inhalt, Freihand-Punkte) – nicht im Inspector bearbeitbar.</summary>
    Data,
}

/// <summary>Beschreibt einen Text-Parameter (Formel, Schrifttext).</summary>
public sealed record TextParamDescriptor(string Key, string DisplayName, string Default, TextParamKind Kind = TextParamKind.Text)
{
    public string Label => L.T(DisplayName);
}

/// <summary>
/// Eine Shape in einer Szene: Typ + Parameterwerte. Reines Datenobjekt (serialisierbar, UI-frei).
/// Fehlende Werte gelten als Standardwert des Typs.
/// </summary>
public sealed class ShapeDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string TypeId { get; set; } = "circle";

    public string Name { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public Dictionary<string, double> Values { get; set; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> Texts { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Effektkette dieser Shape (Reihenfolge = Verarbeitungsreihenfolge).</summary>
    public List<Effects.EffectDefinition> Effects { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public ShapeType Type => ShapeRegistry.Get(TypeId);

    public double Get(string key)
    {
        var d = ShapeRegistry.FindParam(TypeId, key) ?? throw new KeyNotFoundException($"Parameter „{key}“ gibt es bei {TypeId} nicht.");
        return Values.TryGetValue(key, out var v) ? d.Clamp(v) : d.Default;
    }

    public float GetF(string key) => (float)Get(key);

    public int GetI(string key) => (int)Math.Round(Get(key));

    public void Set(string key, double value)
    {
        var d = ShapeRegistry.FindParam(TypeId, key) ?? throw new KeyNotFoundException($"Parameter „{key}“ gibt es bei {TypeId} nicht.");
        Values[key] = d.Clamp(value);
    }

    public string GetText(string key)
    {
        if (Texts.TryGetValue(key, out var t))
        {
            return t;
        }

        return Type.TextParams.FirstOrDefault(p => p.Key == key)?.Default ?? string.Empty;
    }

    public void SetText(string key, string value) => Texts[key] = value;

    /// <summary>Transformationsmatrix aus Skalierung, Scherung, Rotation und Position.</summary>
    public Matrix3x2 GetTransform()
    {
        var scale = Matrix3x2.CreateScale(GetF(CommonParams.ScaleX), GetF(CommonParams.ScaleY));
        var shear = Matrix3x2.CreateSkew(GetF(CommonParams.Shear), 0);
        var rot = Matrix3x2.CreateRotation(GetF(CommonParams.Rotation) * MathF.PI / 180f);
        var pos = Matrix3x2.CreateTranslation(GetF(CommonParams.PosX), GetF(CommonParams.PosY));
        return scale * shear * rot * pos;
    }

    public ShapeDefinition Clone() => new()
    {
        Id = Guid.NewGuid(),
        TypeId = TypeId,
        Name = Name,
        Enabled = Enabled,
        Values = new Dictionary<string, double>(Values, StringComparer.Ordinal),
        Texts = new Dictionary<string, string>(Texts, StringComparer.Ordinal),
        Effects = [.. Effects.Select(e => e.Clone(keepId: true))],
    };
}

/// <summary>Parameter, die jede Shape hat (Transform, Zeichenanteil, Gewichtung).</summary>
public static class CommonParams
{
    public const string PosX = "posX";
    public const string PosY = "posY";
    public const string Rotation = "rotation";
    public const string ScaleX = "scaleX";
    public const string ScaleY = "scaleY";
    public const string Shear = "shear";
    public const string TraceStart = "traceStart";
    public const string TraceEnd = "traceEnd";
    public const string Weight = "weight";

    public static IReadOnlyList<ParamDescriptor> All { get; } =
    [
        new(PosX, "Position X", -2, 2, 0, Group: "Transform"),
        new(PosY, "Position Y", -2, 2, 0, Group: "Transform"),
        new(Rotation, "Rotation", -360, 360, 0, Unit: "°", Group: "Transform"),
        new(ScaleX, "Skalierung X", -4, 4, 1, Group: "Transform"),
        new(ScaleY, "Skalierung Y", -4, 4, 1, Group: "Transform"),
        new(Shear, "Scherung", -1.5, 1.5, 0, Group: "Transform"),
        new(TraceStart, "Zeichnen ab", 0, 1, 0, Group: "Zeichnen"),
        new(TraceEnd, "Zeichnen bis", 0, 1, 1, Group: "Zeichnen"),
        new(Weight, "Gewichtung", 0.05, 10, 1, Group: "Zeichnen"),
    ];
}

/// <summary>Eine Szene: mehrere Shapes, die nacheinander in einem Bildzyklus gezeichnet werden.</summary>
public sealed class Scene
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "Szene";

    public List<ShapeDefinition> Shapes { get; set; } = [];

    public SceneRenderSettings Render { get; set; } = new();
}

/// <summary>Wie die Szene in ein Signal umgesetzt wird.</summary>
public sealed class SceneRenderSettings
{
    /// <summary>Reihenfolge der Teilzüge innerhalb einer Shape optimieren (Nearest-Neighbor + 2-opt).</summary>
    public bool OptimizePaths { get; set; } = true;

    /// <summary>Sprunggeschwindigkeit relativ zum Zeichnen (1 = gleich schnell; höher = Sprünge dunkler).</summary>
    public double BlankingSpeed { get; set; } = 6;

    /// <summary>Ecken-Verweilen 0..1 (knackigere Kanten).</summary>
    public double CornerDwell { get; set; }

    /// <summary>Auflösung der Abtasttabelle pro Shape (Zweierpotenz).</summary>
    public int LutSize { get; set; } = 8192;

    public SceneRenderSettings Clone() => (SceneRenderSettings)MemberwiseClone();
}
