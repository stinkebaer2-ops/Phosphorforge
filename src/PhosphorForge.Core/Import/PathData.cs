using System.Globalization;
using System.Numerics;
using PhosphorForge.Core.Geometry;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Core.Import;

/// <summary>Parser für SVG-Pfaddaten (Attribut d). Unterstützt M L H V C S Q T A Z, absolut und relativ.</summary>
public static class PathData
{
    public static List<Polyline> Parse(string d, float tolerance)
    {
        var result = new List<Polyline>();
        var tok = new Tokenizer(d);
        var current = new List<Vector2>();
        var pos = Vector2.Zero;
        var start = Vector2.Zero;
        var lastControl = Vector2.Zero;
        var lastCmd = ' ';
        var cmd = ' ';

        void Finish(bool closed)
        {
            if (current.Count > 1)
            {
                result.Add(new Polyline(current, closed && current.Count > 2));
            }

            current = [];
        }

        while (true)
        {
            if (tok.TryCommand(out var c))
            {
                cmd = c;
            }
            else if (cmd == ' ' || !tok.HasMore)
            {
                break;
            }
            else if (!tok.PeekNumber())
            {
                throw new FormatException(L.F("Unerwartetes Zeichen in Pfaddaten bei Position {0}.", tok.Position));
            }

            var rel = char.IsLower(cmd);
            var upper = char.ToUpperInvariant(cmd);
            var basePos = rel ? pos : Vector2.Zero;
            switch (upper)
            {
                case 'M':
                    Finish(false);
                    pos = basePos + tok.Point();
                    start = pos;
                    current.Add(pos);
                    cmd = rel ? 'l' : 'L'; // weitere Koordinaten nach M sind Linien
                    break;
                case 'L':
                    pos = basePos + tok.Point();
                    current.Add(pos);
                    break;
                case 'H':
                    pos = new Vector2((rel ? pos.X : 0) + tok.Number(), pos.Y);
                    current.Add(pos);
                    break;
                case 'V':
                    pos = new Vector2(pos.X, (rel ? pos.Y : 0) + tok.Number());
                    current.Add(pos);
                    break;
                case 'C':
                {
                    var c1 = basePos + tok.Point();
                    var c2 = basePos + tok.Point();
                    var e = basePos + tok.Point();
                    EnsureStart(current, pos);
                    Curves.CubicBezier(current, pos, c1, c2, e, tolerance);
                    lastControl = c2;
                    pos = e;
                    break;
                }

                case 'S':
                {
                    var c1 = lastCmd is 'C' or 'S' ? (2 * pos) - lastControl : pos;
                    var c2 = basePos + tok.Point();
                    var e = basePos + tok.Point();
                    EnsureStart(current, pos);
                    Curves.CubicBezier(current, pos, c1, c2, e, tolerance);
                    lastControl = c2;
                    pos = e;
                    break;
                }

                case 'Q':
                {
                    var q = basePos + tok.Point();
                    var e = basePos + tok.Point();
                    EnsureStart(current, pos);
                    Curves.QuadraticBezier(current, pos, q, e, tolerance);
                    lastControl = q;
                    pos = e;
                    break;
                }

                case 'T':
                {
                    var q = lastCmd is 'Q' or 'T' ? (2 * pos) - lastControl : pos;
                    var e = basePos + tok.Point();
                    EnsureStart(current, pos);
                    Curves.QuadraticBezier(current, pos, q, e, tolerance);
                    lastControl = q;
                    pos = e;
                    break;
                }

                case 'A':
                {
                    var rx = Math.Abs(tok.Number());
                    var ry = Math.Abs(tok.Number());
                    var rot = tok.Number();
                    var large = tok.Flag();
                    var sweep = tok.Flag();
                    var e = basePos + tok.Point();
                    EnsureStart(current, pos);
                    AppendArc(current, pos, e, rx, ry, rot, large, sweep, tolerance);
                    pos = e;
                    break;
                }

                case 'Z':
                    if (current.Count > 0 && Vector2.Distance(current[^1], start) < 1e-6f)
                    {
                        current.RemoveAt(current.Count - 1);
                    }

                    Finish(true);
                    pos = start;
                    current.Add(pos);
                    cmd = ' ';
                    break;
                default:
                    throw new FormatException(L.F("Unbekannter Pfadbefehl „{0}“.", cmd));
            }

            lastCmd = upper;
        }

        Finish(false);
        return result;
    }

    private static void EnsureStart(List<Vector2> current, Vector2 pos)
    {
        if (current.Count == 0)
        {
            current.Add(pos);
        }
    }

    /// <summary>Elliptischer Bogen nach SVG-Spezifikation (Endpunkt- → Mittelpunkt-Parametrisierung).</summary>
    private static void AppendArc(List<Vector2> output, Vector2 p0, Vector2 p1, float rx, float ry, float rotationDeg, bool largeArc, bool sweep, float tolerance)
    {
        if (rx < 1e-9f || ry < 1e-9f || Vector2.Distance(p0, p1) < 1e-9f)
        {
            output.Add(p1);
            return;
        }

        var phi = rotationDeg * MathF.PI / 180f;
        var cos = MathF.Cos(phi);
        var sin = MathF.Sin(phi);
        var dx = (p0.X - p1.X) / 2;
        var dy = (p0.Y - p1.Y) / 2;
        var x1 = (cos * dx) + (sin * dy);
        var y1 = (-sin * dx) + (cos * dy);

        // Radien vergrößern, falls zu klein (Spezifikation F.6.6)
        var lambda = (x1 * x1 / (rx * rx)) + (y1 * y1 / (ry * ry));
        if (lambda > 1)
        {
            var s = MathF.Sqrt(lambda);
            rx *= s;
            ry *= s;
        }

        var num = (rx * rx * ry * ry) - (rx * rx * y1 * y1) - (ry * ry * x1 * x1);
        var den = (rx * rx * y1 * y1) + (ry * ry * x1 * x1);
        var coef = MathF.Sqrt(MathF.Max(0, num / den)) * (largeArc == sweep ? -1 : 1);
        var cx1 = coef * rx * y1 / ry;
        var cy1 = -coef * ry * x1 / rx;
        var cx = (cos * cx1) - (sin * cy1) + ((p0.X + p1.X) / 2);
        var cy = (sin * cx1) + (cos * cy1) + ((p0.Y + p1.Y) / 2);

        var theta1 = Angle(1, 0, (x1 - cx1) / rx, (y1 - cy1) / ry);
        var delta = Angle((x1 - cx1) / rx, (y1 - cy1) / ry, (-x1 - cx1) / rx, (-y1 - cy1) / ry);
        if (!sweep && delta > 0)
        {
            delta -= MathF.Tau;
        }
        else if (sweep && delta < 0)
        {
            delta += MathF.Tau;
        }

        var r = MathF.Max(rx, ry);
        var stepAngle = 2 * MathF.Acos(MathF.Max(-1, 1 - (tolerance / r)));
        var steps = Math.Clamp((int)MathF.Ceiling(MathF.Abs(delta) / MathF.Max(stepAngle, 0.01f)), 2, 2048);
        for (var i = 1; i <= steps; i++)
        {
            var t = theta1 + (delta * i / steps);
            var ex = rx * MathF.Cos(t);
            var ey = ry * MathF.Sin(t);
            output.Add(i == steps ? p1 : new Vector2((cos * ex) - (sin * ey) + cx, (sin * ex) + (cos * ey) + cy));
        }
    }

    private static float Angle(float ux, float uy, float vx, float vy)
    {
        var a = MathF.Atan2(vy, vx) - MathF.Atan2(uy, ux);
        return a;
    }

    /// <summary>Zerlegt Pfaddaten in Befehle und Zahlen (auch kompakte Schreibweisen wie „1.5.5“ oder „10-5“).</summary>
    internal ref struct Tokenizer(string text)
    {
        private readonly string _s = text;
        private int _i;

        public readonly int Position => _i;

        public bool HasMore
        {
            get
            {
                SkipSeparators();
                return _i < _s.Length;
            }
        }

        public bool TryCommand(out char c)
        {
            SkipSeparators();
            if (_i < _s.Length && char.IsLetter(_s[_i]) && _s[_i] is not ('e' or 'E'))
            {
                c = _s[_i++];
                return true;
            }

            c = ' ';
            return false;
        }

        public bool PeekNumber()
        {
            SkipSeparators();
            return _i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] is '-' or '+' or '.');
        }

        public float Number() => TryNumber(out var f) ? f : throw new FormatException(L.F("Zahl erwartet bei Position {0}.", _i));

        public Vector2 Point() => new(Number(), Number());

        /// <summary>Bogen-Flags sind einzelne Ziffern 0/1 und dürfen ohne Trenner folgen.</summary>
        public bool Flag()
        {
            SkipSeparators();
            if (_i < _s.Length && _s[_i] is '0' or '1')
            {
                return _s[_i++] == '1';
            }

            throw new FormatException(L.F("Bogen-Flag erwartet bei Position {0}.", _i));
        }

        public bool TryNumber(out float value)
        {
            SkipSeparators();
            var start = _i;
            if (_i < _s.Length && _s[_i] is '-' or '+')
            {
                _i++;
            }

            var digits = false;
            var dot = false;
            while (_i < _s.Length)
            {
                var ch = _s[_i];
                if (char.IsDigit(ch))
                {
                    digits = true;
                    _i++;
                }
                else if (ch == '.' && !dot)
                {
                    dot = true;
                    _i++;
                }
                else
                {
                    break;
                }
            }

            if (digits && _i < _s.Length && _s[_i] is 'e' or 'E')
            {
                var save = _i;
                _i++;
                if (_i < _s.Length && _s[_i] is '-' or '+')
                {
                    _i++;
                }

                if (_i < _s.Length && char.IsDigit(_s[_i]))
                {
                    while (_i < _s.Length && char.IsDigit(_s[_i]))
                    {
                        _i++;
                    }
                }
                else
                {
                    _i = save;
                }
            }

            if (!digits)
            {
                _i = start;
                value = 0;
                return false;
            }

            value = float.Parse(_s.AsSpan(start, _i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            return true;
        }

        private void SkipSeparators()
        {
            while (_i < _s.Length && (char.IsWhiteSpace(_s[_i]) || _s[_i] == ','))
            {
                _i++;
            }
        }
    }
}
