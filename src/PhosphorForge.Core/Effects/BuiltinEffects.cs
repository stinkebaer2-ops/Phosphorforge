using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Shapes;

namespace PhosphorForge.Core.Effects;

/// <summary>Die eingebauten Effekte.</summary>
public static class BuiltinEffects
{
    public static IReadOnlyList<EffectType> All { get; } =
    [
        new SpinEffect(),
        new TwistEffect(),
        new WaveEffect(),
        new KaleidoscopeEffect(),
        new MirrorEffect(),
        new QuantizeEffect(),
        new SaturationEffect(),
        new JitterEffect(),
        new LowpassEffect(),
        new EchoEffect(),
    ];

    internal static void Rotate(ref float x, ref float y, double radians)
    {
        Dsp.FastMath.SinCos(radians, out var sd, out var cd);
        var c = (float)cd;
        var s = (float)sd;
        var nx = (x * c) - (y * s);
        y = (x * s) + (y * c);
        x = nx;
    }
}

// ---------------------------------------------------------------- Drehen
internal sealed class SpinEffect : EffectType
{
    public override string Id => "spin";

    public override string DisplayName => "Drehen";

    public override string Description => "Dreht das Bild fest oder dauerhaft.";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("angle", "Winkel", -180, 180, 0, Unit: "°"),
        new("speed", "Drehtempo", -720, 720, 90, Unit: "°/s"),
    ];

    public override EffectProcessor Create(EffectDefinition d, double sampleRate) => new Processor(d.Get("angle"), d.Get("speed"));

    private sealed class Processor(double angle, double speed) : EffectProcessor
    {
        private readonly double _angle = angle * Math.PI / 180;
        private readonly double _speed = speed * Math.PI / 180;

        public override void Process(ref float x, ref float y, int copy, ref readonly SampleContext c)
        {
            var a = _angle + (_speed * c.Time);
            BuiltinEffects.Rotate(ref x, ref y, a);
        }
    }
}

// ---------------------------------------------------------------- Wirbel
internal sealed class TwistEffect : EffectType
{
    public override string Id => "twist";

    public override string DisplayName => "Wirbel";

    public override string Description => "Dreht außen stärker als innen – Spiralen aus jeder Form.";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("amount", "Stärke", -720, 720, 180, Unit: "°"),
        new("speed", "Pendeln", 0, 10, 0, Unit: " Hz"),
    ];

    public override EffectProcessor Create(EffectDefinition d, double sampleRate) => new Processor(d.Get("amount"), d.Get("speed"));

    private sealed class Processor(double amount, double speed) : EffectProcessor
    {
        private readonly double _amount = amount * Math.PI / 180;
        private double _kTime = double.NaN;
        private double _k = 1;

        public override void Process(ref float x, ref float y, int copy, ref readonly SampleContext c)
        {
            var r = Math.Sqrt((x * x) + (y * y));
            if (speed > 0 && c.Time != _kTime)
            {
                _k = Dsp.FastMath.SinTurns(speed * c.Time); // gleiche Zeit für alle Stimmen: einmal rechnen
                _kTime = c.Time;
            }

            var k = _k;
            BuiltinEffects.Rotate(ref x, ref y, _amount * r * k);
        }
    }
}

// ---------------------------------------------------------------- Welle
internal sealed class WaveEffect : EffectType
{
    public override string Id => "wave";

    public override string DisplayName => "Welle";

    public override string Description => "Wellenförmige Verformung, die durch das Bild läuft.";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("amount", "Stärke", 0, 0.5, 0.08),
        new("frequency", "Wellen", 0.5, 20, 3),
        new("speed", "Tempo", -10, 10, 1, Unit: " Hz"),
        ParamDescriptor.Choice("axis", "Richtung", ["Waagerecht", "Senkrecht", "Beide"], 0),
    ];

    public override EffectProcessor Create(EffectDefinition d, double sampleRate) =>
        new Processor(d.Get("amount"), d.Get("frequency"), d.Get("speed"), d.GetI("axis"));

    private sealed class Processor(double amount, double frequency, double speed, int axis) : EffectProcessor
    {
        public override void Process(ref float x, ref float y, int copy, ref readonly SampleContext c)
        {
            var t = speed * c.Time;
            if (axis != 1)
            {
                y += (float)(amount * Dsp.FastMath.SinTurns((frequency * x * 0.5) + t));
            }

            if (axis != 0)
            {
                x += (float)(amount * Dsp.FastMath.SinTurns((frequency * y * 0.5) + t + 0.25));
            }
        }
    }
}

// ---------------------------------------------------------------- Kaleidoskop
internal sealed class KaleidoscopeEffect : EffectType
{
    public override string Id => "kaleido";

    public override string DisplayName => "Kaleidoskop";

    public override string Description => "Zeichnet die Form mehrfach, gleichmäßig im Kreis verteilt.";

    public override bool ForMaster => false; // braucht die Zeichenphase einer Shape

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("copies", "Kopien", 2, 12, 6, IsInteger: true),
        ParamDescriptor.Choice("mirror", "Jede zweite spiegeln", ["Nein", "Ja"], 1),
        new("offset", "Abstand zur Mitte", 0, 1, 0.4),
    ];

    public override EffectProcessor Create(EffectDefinition d, double sampleRate) =>
        new Processor(d.GetI("copies"), d.GetI("mirror") == 1, d.Get("offset"));

    private sealed class Processor(int copies, bool mirror, double offset) : EffectProcessor
    {
        private readonly float[] _cos = [.. Enumerable.Range(0, copies).Select(i => (float)Math.Cos(i * Math.Tau / copies))];
        private readonly float[] _sin = [.. Enumerable.Range(0, copies).Select(i => (float)Math.Sin(i * Math.Tau / copies))];

        public override bool RemapsPhase => true;

        public override double RemapPhase(double u, out int copy)
        {
            var f = u * copies;
            copy = Math.Clamp((int)f, 0, copies - 1);
            return f - copy;
        }

        public override void Process(ref float x, ref float y, int copy, ref readonly SampleContext c)
        {
            if (mirror && (copy & 1) == 1)
            {
                x = -x;
            }

            y += (float)offset;
            var k = (uint)copy < (uint)_cos.Length ? copy : 0;
            var rc = _cos[k];
            var rs = _sin[k];
            (x, y) = ((x * rc) - (y * rs), (x * rs) + (y * rc));
        }
    }
}

// ---------------------------------------------------------------- Spiegeln / Falten
internal sealed class MirrorEffect : EffectType
{
    public override string Id => "mirror";

    public override string DisplayName => "Spiegeln";

    public override string Description => "Spiegelt oder faltet das Bild an einer Achse.";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        ParamDescriptor.Choice("mode", "Art", ["X spiegeln", "Y spiegeln", "An X falten", "An Y falten", "In Viertel falten"], 2),
    ];

    public override EffectProcessor Create(EffectDefinition d, double sampleRate) => new Processor(d.GetI("mode"));

    private sealed class Processor(int mode) : EffectProcessor
    {
        public override void Process(ref float x, ref float y, int copy, ref readonly SampleContext c)
        {
            switch (mode)
            {
                case 0: x = -x; break;
                case 1: y = -y; break;
                case 2: x = MathF.Abs(x); break;
                case 3: y = MathF.Abs(y); break;
                default:
                    x = MathF.Abs(x);
                    y = MathF.Abs(y);
                    break;
            }
        }
    }
}

// ---------------------------------------------------------------- Raster (Quantisieren)
internal sealed class QuantizeEffect : EffectType
{
    public override string Id => "quantize";

    public override string DisplayName => "Raster";

    public override string Description => "Rastet Punkte auf ein Gitter ein – Pixel-Look, rauer Klang.";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("steps", "Stufen", 2, 256, 24, IsInteger: true),
        new("mix", "Mischung", 0, 1, 1),
    ];

    public override EffectProcessor Create(EffectDefinition d, double sampleRate) => new Processor(d.GetI("steps"), d.GetF("mix"));

    private sealed class Processor(int steps, float mix) : EffectProcessor
    {
        private readonly float _half = steps / 2f;

        public override void Process(ref float x, ref float y, int copy, ref readonly SampleContext c)
        {
            var qx = MathF.Round(x * _half) / _half;
            var qy = MathF.Round(y * _half) / _half;
            x += (qx - x) * mix;
            y += (qy - y) * mix;
        }
    }
}

// ---------------------------------------------------------------- Sättigung / Faltung
internal sealed class SaturationEffect : EffectType
{
    public override string Id => "saturate";

    public override string DisplayName => "Sättigung";

    public override string Description => "Drückt den Rand nach innen (weich) oder faltet ihn zurück (Wavefolder).";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("drive", "Antrieb", 1, 20, 3),
        ParamDescriptor.Choice("mode", "Art", ["Weich", "Falten"], 0),
    ];

    public override EffectProcessor Create(EffectDefinition d, double sampleRate) => new Processor(d.GetF("drive"), d.GetI("mode") == 1);

    private sealed class Processor(float drive, bool fold) : EffectProcessor
    {
        private readonly float _norm = 1f / Dsp.FastMath.Tanh(drive);

        public override void Process(ref float x, ref float y, int copy, ref readonly SampleContext c)
        {
            if (fold)
            {
                x = Fold(x * drive);
                y = Fold(y * drive);
            }
            else
            {
                x = Dsp.FastMath.Tanh(x * drive) * _norm;
                y = Dsp.FastMath.Tanh(y * drive) * _norm;
            }
        }

        // Dreiecksfaltung in [-1, 1]: Werte über 1 werden zurückgespiegelt.
        private static float Fold(float v)
        {
            var t = (v + 1f) * 0.25f;
            t -= MathF.Floor(t);
            return t < 0.5f ? (t * 4f) - 1f : 3f - (t * 4f);
        }
    }
}

// ---------------------------------------------------------------- Zittern
internal sealed class JitterEffect : EffectType
{
    public override string Id => "jitter";

    public override string DisplayName => "Zittern";

    public override string Description => "Fügt Rauschen hinzu – unruhiger Strahl, rauschender Klang.";

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("amount", "Stärke", 0, 0.2, 0.01),
    ];

    public override EffectProcessor Create(EffectDefinition d, double sampleRate) => new Processor(d.GetF("amount"));

    private sealed class Processor(float amount) : EffectProcessor
    {
        private uint _state = 0x12345678;

        public override void Process(ref float x, ref float y, int copy, ref readonly SampleContext c)
        {
            x += amount * Next();
            y += amount * Next();
        }

        private float Next()
        {
            var s = _state;
            s ^= s << 13;
            s ^= s >> 17;
            s ^= s << 5;
            _state = s;
            return (s / (float)uint.MaxValue * 2f) - 1f;
        }
    }
}

// ---------------------------------------------------------------- Tiefpass (nur Master)
internal sealed class LowpassEffect : EffectType
{
    public override string Id => "lowpass";

    public override string DisplayName => "Tiefpass";

    public override string Description => "Rundet Ecken ab und macht den Klang weicher.";

    public override bool ForShapes => false;

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("cutoff", "Grenzfrequenz", 20, 20000, 4000, Unit: " Hz"),
        ParamDescriptor.Choice("poles", "Steilheit", ["6 dB/Okt", "12 dB/Okt"], 1),
    ];

    public override EffectProcessor Create(EffectDefinition d, double sampleRate) => new Processor(d.Get("cutoff"), d.GetI("poles") + 1, sampleRate);

    private sealed class Processor : EffectProcessor
    {
        private readonly float _a;
        private readonly int _poles;
        private float _x1;
        private float _y1;
        private float _x2;
        private float _y2;

        public Processor(double cutoff, int poles, double sampleRate)
        {
            _poles = poles;
            var fc = Math.Min(cutoff, sampleRate * 0.45);
            _a = (float)(1 - Math.Exp(-Math.Tau * fc / sampleRate));
        }

        public override void Process(ref float x, ref float y, int copy, ref readonly SampleContext c)
        {
            _x1 += _a * (x - _x1);
            _y1 += _a * (y - _y1);
            if (_poles == 1)
            {
                x = _x1;
                y = _y1;
                return;
            }

            _x2 += _a * (_x1 - _x2);
            _y2 += _a * (_y1 - _y2);
            x = _x2;
            y = _y2;
        }

        public override void AdoptState(EffectProcessor previous)
        {
            var p = (Processor)previous;
            (_x1, _y1, _x2, _y2) = (p._x1, p._y1, p._x2, p._y2);
        }
    }
}

// ---------------------------------------------------------------- Echo (nur Master)
internal sealed class EchoEffect : EffectType
{
    public const double MaxDelaySeconds = 2.0;

    public override string Id => "echo";

    public override string DisplayName => "Echo";

    public override string Description => "Wiederholt das Signal verzögert – Nachbilder und Hall.";

    public override bool ForShapes => false;

    public override IReadOnlyList<ParamDescriptor> Params { get; } =
    [
        new("time", "Zeit", 1, MaxDelaySeconds * 1000, 250, Unit: " ms"),
        new("feedback", "Rückkopplung", 0, 0.95, 0.4),
        new("mix", "Mischung", 0, 1, 0.35),
        new("rotate", "Drehung je Echo", -180, 180, 0, Unit: "°"),
    ];

    public override EffectProcessor Create(EffectDefinition d, double sampleRate) =>
        new Processor(d.Get("time") / 1000, d.GetF("feedback"), d.GetF("mix"), d.Get("rotate"), sampleRate);

    private sealed class Processor : EffectProcessor
    {
        private readonly int _delay;
        private readonly float _feedback;
        private readonly float _mix;
        private readonly float _cos;
        private readonly float _sin;
        private float[] _bufX;
        private float[] _bufY;
        private int _write;

        public Processor(double seconds, float feedback, float mix, double rotateDeg, double sampleRate)
        {
            var size = (int)Math.Ceiling(MaxDelaySeconds * sampleRate) + 1;
            _bufX = new float[size];
            _bufY = new float[size];
            _delay = Math.Clamp((int)Math.Round(seconds * sampleRate), 1, size - 1);
            _feedback = feedback;
            _mix = mix;
            var a = rotateDeg * Math.PI / 180;
            _cos = (float)Math.Cos(a);
            _sin = (float)Math.Sin(a);
        }

        public override void Process(ref float x, ref float y, int copy, ref readonly SampleContext c)
        {
            var n = _bufX.Length;
            var read = _write - _delay;
            if (read < 0)
            {
                read += n;
            }

            // Verzögertes Signal, optional gedreht (jedes Echo erscheint weiter verdreht).
            var dx = (_bufX[read] * _cos) - (_bufY[read] * _sin);
            var dy = (_bufX[read] * _sin) + (_bufY[read] * _cos);
            _bufX[_write] = x + (dx * _feedback);
            _bufY[_write] = y + (dy * _feedback);
            _write = _write + 1 == n ? 0 : _write + 1;
            x += (dx - x) * _mix;
            y += (dy - y) * _mix;
        }

        public override void AdoptState(EffectProcessor previous)
        {
            // Puffer übernehmen (gleiche Größe = gleiche Samplerate), statt sie zu kopieren.
            var p = (Processor)previous;
            if (p._bufX.Length == _bufX.Length)
            {
                (_bufX, _bufY, _write) = (p._bufX, p._bufY, p._write);
            }
        }
    }
}
