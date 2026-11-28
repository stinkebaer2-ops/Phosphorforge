using PhosphorForge.Core.Formulas;
using PhosphorForge.Core.Geometry;

namespace PhosphorForge.Core.Shapes;

/// <summary>
/// Formel-Shape: x(t) und y(t) frei eingeben, t läuft von 0 bis 1.
/// Ohne zeitabhängige Variablen wird die Kurve vorab nach Bogenlänge abgetastet,
/// sonst live pro Sample berechnet (siehe Szenen-Compiler).
/// </summary>
public sealed class FormulaShapeType : ShapeType
{
    public const string XKey = "x";
    public const string YKey = "y";

    public override string Id => "formula";

    public override string DisplayName => "Formel";

    public override string Category => "Formel";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("resolution", "Auflösung (Punkte)", 16, 8192, 1024, IsInteger: true),
        ParamDescriptor.Choice("closed", "Geschlossen", ["Nein", "Ja"], 1),
    ];

    public override IReadOnlyList<TextParamDescriptor> TextParams { get; } =
    [
        new(XKey, "x(t) =", "0.8 * sin(tau * t * 3)", TextParamKind.Formula),
        new(YKey, "y(t) =", "0.8 * cos(tau * t * 2)", TextParamKind.Formula),
    ];

    /// <summary>Kompiliert beide Formeln; Fehler werden zurückgegeben statt geworfen.</summary>
    public static (FormulaResult X, FormulaResult Y) CompileFormulas(ShapeDefinition s) =>
        (FormulaCompiler.Compile(s.GetText(XKey)), FormulaCompiler.Compile(s.GetText(YKey)));

    public override PathSet Build(ShapeDefinition s)
    {
        var (fx, fy) = CompileFormulas(s);
        if (!fx.Success || !fy.Success)
        {
            return new PathSet();
        }

        var n = s.GetI("resolution");
        var closed = s.GetI("closed") == 1;
        var vars = new double[FormulaVariables.Count];
        var pts = new System.Numerics.Vector2[closed ? n : n + 1];
        for (var i = 0; i < pts.Length; i++)
        {
            vars[FormulaVariables.T] = (double)i / n;
            var x = fx.Formula!.Evaluate(vars);
            var y = fy.Formula!.Evaluate(vars);
            pts[i] = new((float)(double.IsFinite(x) ? x : 0), (float)(double.IsFinite(y) ? y : 0));
        }

        return PathSet.Single(new Polyline(pts, closed));
    }
}
