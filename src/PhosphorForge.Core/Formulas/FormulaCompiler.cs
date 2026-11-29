using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using NCalc;
using NCalc.Factories;
using Linq = System.Linq.Expressions;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Core.Formulas;

/// <summary>Fertig kompilierte Formel. <see cref="Evaluate"/> ist allokationsfrei und thread-sicher.</summary>
public sealed class CompiledFormula(string source, Func<double[], double> evaluate, bool isTimeVarying)
{
    public string Source { get; } = source;

    /// <summary>Wertet die Formel mit dem Variablen-Array (Slots aus <see cref="FormulaVariables"/>) aus.</summary>
    public Func<double[], double> Evaluate { get; } = evaluate;

    /// <summary>True, wenn die Formel außer t weitere Variablen nutzt (time, lfo, …) und daher live berechnet werden muss.</summary>
    public bool IsTimeVarying { get; } = isTimeVarying;
}

/// <summary>Ergebnis einer Kompilierung: entweder eine Formel oder eine verständliche Fehlermeldung.</summary>
public sealed record FormulaResult(CompiledFormula? Formula, string? Error, int? ErrorPosition)
{
    public bool Success => Formula is not null;
}

/// <summary>
/// Sicherer Formel-Compiler: NCalc parst den Text zu einem Syntaxbaum, den wir selbst in einen
/// typisierten LINQ-Ausdruck übersetzen und zu einem Delegate kompilieren. Es gibt keine Auswertung
/// beliebigen Codes: nur Zahlen, die freigegebenen Variablen und eine feste Funktionsliste.
/// Ergebnisse werden zwischengespeichert; ungültige Eingaben werfen nie, sondern liefern einen Fehlertext.
/// </summary>
public static partial class FormulaCompiler
{
    private const int MaxCacheEntries = 512;
    private const int MaxLength = 2000;
    private static readonly ConcurrentDictionary<string, FormulaResult> Cache = new(StringComparer.Ordinal);

    /// <summary>Liste der erlaubten Funktionen mit Parameteranzahl (für Hilfe und Autovervollständigung).</summary>
    public static IReadOnlyDictionary<string, int> Functions { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["sin"] = 1, ["cos"] = 1, ["tan"] = 1, ["asin"] = 1, ["acos"] = 1, ["atan"] = 1,
        ["abs"] = 1, ["sqrt"] = 1, ["exp"] = 1, ["log"] = 1, ["log10"] = 1,
        ["floor"] = 1, ["ceil"] = 1, ["round"] = 1, ["sign"] = 1, ["frac"] = 1,
        ["saw"] = 1, ["tri"] = 1, ["square"] = 1, ["noise"] = 1,
        ["pow"] = 2, ["min"] = 2, ["max"] = 2, ["atan2"] = 2, ["mod"] = 2,
        ["clamp"] = 3, ["lerp"] = 3, ["if"] = 3,
    };

    /// <summary>Konstanten, die wie Variablen geschrieben werden.</summary>
    public static IReadOnlyDictionary<string, double> Constants { get; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
    {
        ["pi"] = Math.PI,
        ["tau"] = Math.Tau,
        ["e"] = Math.E,
    };

    public static FormulaResult Compile(string? text)
    {
        text ??= string.Empty;
        if (Cache.TryGetValue(text, out var cached))
        {
            return cached;
        }

        var result = CompileUncached(text);
        if (Cache.Count >= MaxCacheEntries)
        {
            Cache.Clear();
        }

        Cache[text] = result;
        return result;
    }

    private static FormulaResult CompileUncached(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new FormulaResult(null, L.T("Formel ist leer."), 0);
        }

        if (text.Length > MaxLength)
        {
            return new FormulaResult(null, L.F("Formel ist zu lang (max. {0} Zeichen).", MaxLength), MaxLength);
        }

        LogicalExpression ast;
        try
        {
            ast = LogicalExpressionFactory.Create(text, new LogicalExpressionParserOptions(), CultureInfo.InvariantCulture, CancellationToken.None);
        }
        catch (Exception ex)
        {
            return new FormulaResult(null, L.T("Syntaxfehler: ") + CleanMessage(ex.Message), ExtractPosition(ex.Message, text));
        }

        try
        {
            var vars = Linq.Expression.Parameter(typeof(double[]), "v");
            var builder = new Builder(vars);
            var body = builder.Build(ast);
            var lambda = Linq.Expression.Lambda<Func<double[], double>>(body, vars).Compile();
            return new FormulaResult(new CompiledFormula(text, lambda, builder.UsesTimeVarying), null, null);
        }
        catch (FormulaException ex)
        {
            return new FormulaResult(null, ex.Message, FindPosition(text, ex.Token));
        }
        catch (Exception ex)
        {
            return new FormulaResult(null, L.T("Formel kann nicht übersetzt werden: ") + ex.Message, null);
        }
    }

    private static string CleanMessage(string message)
    {
        var line = message.Split('\n')[0].Trim();
        return line.Length > 160 ? line[..160] + "…" : line;
    }

    private static int? ExtractPosition(string message, string text)
    {
        // Parlot meldet Positionen als „(line, column)“ bzw. „at position N“.
        var m = PositionRegex().Match(message);
        if (m.Success && int.TryParse(m.Groups["col"].Value, out var col))
        {
            return Math.Clamp(col - 1, 0, text.Length);
        }

        m = OffsetRegex().Match(message);
        if (m.Success && int.TryParse(m.Groups["pos"].Value, out var pos))
        {
            return Math.Clamp(pos, 0, text.Length);
        }

        return null;
    }

    private static int? FindPosition(string text, string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        var i = text.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        return i >= 0 ? i : null;
    }

    [GeneratedRegex(@"\(\s*\d+\s*,\s*(?<col>\d+)\s*\)")]
    private static partial Regex PositionRegex();

    [GeneratedRegex(@"position\s+(?<pos>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex OffsetRegex();

    private sealed class FormulaException(string message, string? token = null) : Exception(message)
    {
        public string? Token { get; } = token;
    }

    /// <summary>Übersetzt den NCalc-Syntaxbaum in einen LINQ-Ausdruck mit double-Werten.</summary>
    private sealed class Builder(Linq.ParameterExpression vars)
    {
        private static readonly Linq.Expression Zero = Linq.Expression.Constant(0.0);
        private static readonly Linq.Expression One = Linq.Expression.Constant(1.0);

        public bool UsesTimeVarying { get; private set; }

        public Linq.Expression Build(LogicalExpression node) => node switch
        {
            ValueExpression v => Value(v),
            Identifier id => Variable(id.Name),
            UnaryExpression u => Unary(u),
            BinaryExpression b => Binary(b),
            TernaryExpression t => Linq.Expression.Condition(IsTrue(Build(t.LeftExpression)), Build(t.MiddleExpression), Build(t.RightExpression)),
            Function f => Call(f),
            _ => throw new FormulaException(L.F("Ausdruck wird nicht unterstützt: {0}", node)),
        };

        private static Linq.Expression Value(ValueExpression v)
        {
            double d = v.Value switch
            {
                double x => x,
                float x => x,
                int x => x,
                long x => x,
                decimal x => (double)x,
                bool x => x ? 1 : 0,
                _ => throw new FormulaException(L.F("Nur Zahlen sind erlaubt, nicht „{0}“.", v.Value), v.Value?.ToString()),
            };
            return Linq.Expression.Constant(d);
        }

        private Linq.Expression Variable(string name)
        {
            if (FormulaVariables.Slots.TryGetValue(name, out var slot))
            {
                if (FormulaVariables.IsTimeVarying(slot))
                {
                    UsesTimeVarying = true;
                }

                return Linq.Expression.ArrayIndex(vars, Linq.Expression.Constant(slot));
            }

            if (Constants.TryGetValue(name, out var c))
            {
                return Linq.Expression.Constant(c);
            }

            throw new FormulaException(L.F("Unbekannte Variable „{0}“. Erlaubt: t, time, freq, note, velocity, lfo1–lfo4, env, macro1–macro8, clock, pi, tau, e.", name), name);
        }

        private Linq.Expression Unary(UnaryExpression u)
        {
            var x = Build(u.Expression);
            return u.Type switch
            {
                UnaryExpressionType.Negate => Linq.Expression.Negate(x),
                UnaryExpressionType.Positive => x,
                UnaryExpressionType.Not => Linq.Expression.Condition(IsTrue(x), Zero, One),
                _ => throw new FormulaException(L.F("Operator {0} wird nicht unterstützt.", u.Type)),
            };
        }

        private Linq.Expression Binary(BinaryExpression b)
        {
            var l = Build(b.LeftExpression);
            var r = Build(b.RightExpression);
            return b.Type switch
            {
                BinaryExpressionType.Plus => Linq.Expression.Add(l, r),
                BinaryExpressionType.Minus => Linq.Expression.Subtract(l, r),
                BinaryExpressionType.Times => Linq.Expression.Multiply(l, r),
                BinaryExpressionType.Div => Linq.Expression.Divide(l, r),
                BinaryExpressionType.Modulo => Static(nameof(FloorMod), l, r),
                // „^“ wird intuitiv als Potenz gelesen, nicht als XOR.
                BinaryExpressionType.Exponentiation or BinaryExpressionType.BitwiseXOr => Linq.Expression.Call(typeof(Math).GetMethod(nameof(Math.Pow))!, l, r),
                BinaryExpressionType.Lesser => Bool(Linq.Expression.LessThan(l, r)),
                BinaryExpressionType.LesserOrEqual => Bool(Linq.Expression.LessThanOrEqual(l, r)),
                BinaryExpressionType.Greater => Bool(Linq.Expression.GreaterThan(l, r)),
                BinaryExpressionType.GreaterOrEqual => Bool(Linq.Expression.GreaterThanOrEqual(l, r)),
                BinaryExpressionType.Equal => Bool(Linq.Expression.Equal(l, r)),
                BinaryExpressionType.NotEqual => Bool(Linq.Expression.NotEqual(l, r)),
                BinaryExpressionType.And => Bool(Linq.Expression.AndAlso(IsTrue(l), IsTrue(r))),
                BinaryExpressionType.Or => Bool(Linq.Expression.OrElse(IsTrue(l), IsTrue(r))),
                _ => throw new FormulaException(L.F("Operator {0} wird nicht unterstützt.", b.Type)),
            };
        }

        private Linq.Expression Call(Function f)
        {
            var name = f.Identifier.Name.ToLowerInvariant();
            if (!Functions.TryGetValue(name, out var arity))
            {
                throw new FormulaException(L.F("Unbekannte Funktion „{0}“.", f.Identifier.Name), f.Identifier.Name);
            }

            var count = f.Parameters.Count;
            if (count != arity)
            {
                throw new FormulaException(L.F("{0}() erwartet {1} Argument(e), nicht {2}.", name, arity, count), f.Identifier.Name);
            }

            var a = new Linq.Expression[count];
            for (var i = 0; i < count; i++)
            {
                a[i] = Build(f.Parameters[i]);
            }

            return name switch
            {
                "sin" => Linq.Expression.Call(typeof(Dsp.FastMath).GetMethod(nameof(Dsp.FastMath.Sin))!, a),
                "cos" => Linq.Expression.Call(typeof(Dsp.FastMath).GetMethod(nameof(Dsp.FastMath.Cos))!, a),
                "tan" => MathCall(nameof(Math.Tan), a),
                "asin" => MathCall(nameof(Math.Asin), a),
                "acos" => MathCall(nameof(Math.Acos), a),
                "atan" => MathCall(nameof(Math.Atan), a),
                "atan2" => MathCall(nameof(Math.Atan2), a),
                "abs" => MathCall(nameof(Math.Abs), a),
                "sqrt" => MathCall(nameof(Math.Sqrt), a),
                "exp" => MathCall(nameof(Math.Exp), a),
                "log" => MathCall(nameof(Math.Log), a),
                "log10" => MathCall(nameof(Math.Log10), a),
                "floor" => MathCall(nameof(Math.Floor), a),
                "ceil" => MathCall(nameof(Math.Ceiling), a),
                "round" => MathCall(nameof(Math.Round), a),
                "sign" => Linq.Expression.Convert(MathCall(nameof(Math.Sign), a), typeof(double)),
                "pow" => MathCall(nameof(Math.Pow), a),
                "min" => MathCall(nameof(Math.Min), a),
                "max" => MathCall(nameof(Math.Max), a),
                "mod" => Static(nameof(FloorMod), a),
                "frac" => Fn(nameof(FormulaFunctions.Frac), a),
                "saw" => Fn(nameof(FormulaFunctions.Saw), a),
                "tri" => Fn(nameof(FormulaFunctions.Tri), a),
                "square" => Fn(nameof(FormulaFunctions.Square), a),
                "noise" => Fn(nameof(FormulaFunctions.Noise), a),
                "clamp" => Fn(nameof(FormulaFunctions.Clamp), a),
                "lerp" => Fn(nameof(FormulaFunctions.Lerp), a),
                "if" => Linq.Expression.Condition(IsTrue(a[0]), a[1], a[2]),
                _ => throw new FormulaException(L.F("Unbekannte Funktion „{0}“.", name), name),
            };
        }

        private static Linq.Expression MathCall(string name, Linq.Expression[] args)
        {
            var types = args.Select(_ => typeof(double)).ToArray();
            var m = typeof(Math).GetMethod(name, types) ?? throw new FormulaException(L.F("Funktion {0} nicht verfügbar.", name));
            return Linq.Expression.Call(m, args);
        }

        private static Linq.Expression Fn(string name, Linq.Expression[] args) =>
            Linq.Expression.Call(typeof(FormulaFunctions).GetMethod(name)!, args);

        private static Linq.Expression Static(string name, params Linq.Expression[] args) =>
            Linq.Expression.Call(typeof(Builder).GetMethod(name, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public)!, args);

        private static Linq.Expression IsTrue(Linq.Expression x) => Linq.Expression.NotEqual(x, Zero);

        private static Linq.Expression Bool(Linq.Expression condition) => Linq.Expression.Condition(condition, One, Zero);

        /// <summary>Modulo mit Vorzeichen des Divisors (wie in der Mathematik, praktisch für Phasen).</summary>
        public static double FloorMod(double a, double b) => b == 0 ? 0 : a - (b * Math.Floor(a / b));
    }
}
