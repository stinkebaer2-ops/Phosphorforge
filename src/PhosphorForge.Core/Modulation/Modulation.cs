namespace PhosphorForge.Core.Modulation;

/// <summary>Wellenform eines LFO.</summary>
public enum LfoShape
{
    Sine,
    Triangle,
    SawUp,
    SawDown,
    Square,
    SampleHold,
    SmoothRandom,
}

/// <summary>Modulationsquellen. Werte: LFO −1..1 (bipolar) bzw. 0..1, Makros/Modrad/Anschlag/Hüllkurve 0..1.</summary>
public enum ModSource
{
    None = 0,
    Lfo1,
    Lfo2,
    Lfo3,
    Lfo4,
    Macro1,
    Macro2,
    Macro3,
    Macro4,
    Macro5,
    Macro6,
    Macro7,
    Macro8,
    ModWheel,
    Velocity,
    Envelope,

    /// <summary>Tonhöhe der zuletzt gespielten Note: (Note − 60) / 48, also C4 = 0, C8 = 1.</summary>
    KeyTrack,
    PitchBend,
}

/// <summary>Ziele, die live im Audio-Thread wirken (unabhängig von einer Shape).</summary>
public enum EngineModTarget
{
    /// <summary>Tonhöhe aller Quellen, ±24 Halbtöne bei Menge 1.</summary>
    Pitch,

    /// <summary>Bildgröße, ±100 %.</summary>
    Size,

    /// <summary>Lautstärke, ±100 %.</summary>
    Volume,

    /// <summary>Gesamtbild verschieben X, ±1.</summary>
    OffsetX,

    /// <summary>Gesamtbild verschieben Y, ±1.</summary>
    OffsetY,

    /// <summary>Gesamtbild drehen, ±180°.</summary>
    Rotation,

    /// <summary>Gesamtbild skalieren, ±100 %.</summary>
    Scale,
}

/// <summary>Transform-Parameter einer Shape, die live (ohne Neukompilieren) moduliert werden.</summary>
public enum ShapeLiveParam
{
    PosX,
    PosY,
    Rotation,
    ScaleX,
    ScaleY,
}

/// <summary>Art eines Modulationsziels.</summary>
public enum ModTargetKind : byte
{
    Engine,
    ShapeLive,
}

/// <summary>Eine Verbindung der Modulationsmatrix im Audio-Thread.</summary>
public readonly record struct ModRoute(ModSource Source, ModTargetKind Kind, int Index, double Amount);

/// <summary>Unveränderliche Routing-Tabelle; die UI baut bei jeder Änderung eine neue und tauscht sie atomar.</summary>
public sealed class ModRouteTable
{
    public static ModRouteTable Empty { get; } = new([]);

    public ModRouteTable(IReadOnlyList<ModRoute> routes)
    {
        Routes = [.. routes.Where(r => r.Source != ModSource.None && double.IsFinite(r.Amount) && r.Amount != 0)];
    }

    public ModRoute[] Routes { get; }
}

/// <summary>Wertebereiche der Ziele (Menge 1 × Quelle 1 = so viel Änderung).</summary>
public static class ModRanges
{
    public static double Engine(EngineModTarget t) => t switch
    {
        EngineModTarget.Pitch => 24,
        EngineModTarget.Rotation => 180,
        _ => 1,
    };

    public static double ShapeLive(ShapeLiveParam p) => p == ShapeLiveParam.Rotation ? 180 : 1;

    /// <summary>Welche Shape-Parameter live moduliert werden (Schlüssel → Live-Parameter).</summary>
    public static bool TryGetLiveParam(string key, out ShapeLiveParam param)
    {
        switch (key)
        {
            case Shapes.CommonParams.PosX: param = ShapeLiveParam.PosX; return true;
            case Shapes.CommonParams.PosY: param = ShapeLiveParam.PosY; return true;
            case Shapes.CommonParams.Rotation: param = ShapeLiveParam.Rotation; return true;
            case Shapes.CommonParams.ScaleX: param = ShapeLiveParam.ScaleX; return true;
            case Shapes.CommonParams.ScaleY: param = ShapeLiveParam.ScaleY; return true;
            default: param = default; return false;
        }
    }
}

/// <summary>Ein LFO. Struct ohne Allokation; nur vom Audio-Thread benutzt.</summary>
public struct Lfo
{
    public double Rate;          // Hz
    public LfoShape Shape;
    public double PhaseOffset;   // 0..1
    public bool Bipolar;

    private double _phase;
    private uint _rng;
    private double _held;
    private double _from;
    private double _to;

    public static Lfo Create(double rate, LfoShape shape = LfoShape.Sine, bool bipolar = true, uint seed = 1) => new()
    {
        Rate = rate,
        Shape = shape,
        Bipolar = bipolar,
        _rng = seed == 0 ? 1u : seed,
    };

    public void Reset()
    {
        _phase = 0;
    }

    /// <summary>Um <paramref name="dt"/> Sekunden weiterlaufen und den neuen Wert liefern.</summary>
    public double Next(double dt)
    {
        var p = _phase + (Rate * dt);
        var wrapped = p >= 1;
        if (wrapped)
        {
            p -= Math.Floor(p);
        }

        _phase = p;
        if (wrapped)
        {
            _from = _to;
            _to = NextRandom();
            _held = _to;
        }

        var ph = p + PhaseOffset;
        ph -= Math.Floor(ph);
        double v = Shape switch
        {
            LfoShape.Sine => Dsp.FastMath.SinTurns(ph),
            LfoShape.Triangle => ph < 0.25 ? ph * 4 : (ph < 0.75 ? 2 - (ph * 4) : (ph * 4) - 4),
            LfoShape.SawUp => (ph * 2) - 1,
            LfoShape.SawDown => 1 - (ph * 2),
            LfoShape.Square => ph < 0.5 ? 1 : -1,
            LfoShape.SampleHold => _held,
            LfoShape.SmoothRandom => _from + ((_to - _from) * (0.5 - (0.5 * Math.Cos(p * Math.PI)))),
            _ => 0,
        };

        return Bipolar ? v : (v * 0.5) + 0.5;
    }

    private double NextRandom()
    {
        // xorshift32 – deterministisch, allokationsfrei.
        var x = _rng == 0 ? 2463534242u : _rng;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _rng = x;
        return (x / (double)uint.MaxValue * 2) - 1;
    }
}

/// <summary>
/// Modulation im Audio-Thread: LFOs, Makros, Modrad usw. berechnen und über die Matrix auf die
/// Live-Ziele verteilen. Wird einmal pro Ausgabe-Frame getickt. Keine Allokation.
/// </summary>
public sealed class ModulationState
{
    public const int LfoCount = 4;
    public const int MacroCount = 8;
    public const int MaxLiveShapes = 64;
    public static readonly int SourceCount = Enum.GetValues<ModSource>().Length;
    public static readonly int EngineTargetCount = Enum.GetValues<EngineModTarget>().Length;
    public static readonly int ShapeLiveParamCount = Enum.GetValues<ShapeLiveParam>().Length;

    private readonly Lfo[] _lfos = new Lfo[LfoCount];
    private readonly double[] _macros = new double[MacroCount];
    private ModRouteTable _routes = ModRouteTable.Empty;
    private ModRouteTable? _pending;

    public ModulationState()
    {
        for (var i = 0; i < LfoCount; i++)
        {
            _lfos[i] = Lfo.Create(0.5 * (i + 1), LfoShape.Sine, true, (uint)(0x9E3779B9 * (i + 1)));
        }
    }

    /// <summary>Aktuelle Quellwerte (Index = <see cref="ModSource"/>).</summary>
    public double[] Sources { get; } = new double[SourceCount];

    /// <summary>Summe der Modulation je Engine-Ziel (bereits mit Bereich multipliziert).</summary>
    public double[] EngineMods { get; } = new double[EngineTargetCount];

    /// <summary>Live-Modulation je Shape (Index = Abschnitt × 5 + Parameter).</summary>
    public double[] ShapeMods { get; } = new double[MaxLiveShapes * ShapeLiveParamCount];

    /// <summary>true, wenn mindestens eine Route ein Shape-Ziel hat (sonst kann die Szene den Schritt überspringen).</summary>
    public bool HasShapeMods { get; private set; }

    public double ModWheel { get; set; }

    public ref Lfo LfoAt(int index) => ref _lfos[Math.Clamp(index, 0, LfoCount - 1)];

    public double GetMacro(int index) => _macros[Math.Clamp(index, 0, MacroCount - 1)];

    public void SetMacro(int index, double value)
    {
        if ((uint)index < MacroCount)
        {
            _macros[index] = Math.Clamp(double.IsFinite(value) ? value : 0, 0, 1);
        }
    }

    /// <summary>Thread-sicher: neue Routing-Tabelle wird beim nächsten Tick übernommen.</summary>
    public void SetRoutes(ModRouteTable table) => Volatile.Write(ref _pending, table ?? ModRouteTable.Empty);

    public void ResetPhases()
    {
        for (var i = 0; i < LfoCount; i++)
        {
            _lfos[i].Reset();
        }
    }

    /// <summary>Einen Frame weiter: Quellen berechnen und Routen anwenden.</summary>
    public void Tick(double dt, double velocity, double envelope, double note, double pitchBend)
    {
        var pending = Interlocked.Exchange(ref _pending, null);
        if (pending is not null)
        {
            _routes = pending;
            Array.Clear(ShapeMods);
            var anyShape = false;
            foreach (var r in pending.Routes)
            {
                anyShape |= r.Kind == ModTargetKind.ShapeLive;
            }

            HasShapeMods = anyShape;
        }

        var s = Sources;
        for (var i = 0; i < LfoCount; i++)
        {
            s[(int)ModSource.Lfo1 + i] = _lfos[i].Next(dt);
        }

        for (var i = 0; i < MacroCount; i++)
        {
            s[(int)ModSource.Macro1 + i] = _macros[i];
        }

        s[(int)ModSource.ModWheel] = ModWheel;
        s[(int)ModSource.Velocity] = velocity;
        s[(int)ModSource.Envelope] = envelope;
        s[(int)ModSource.KeyTrack] = (note - 60) / 48.0;
        s[(int)ModSource.PitchBend] = pitchBend;

        Array.Clear(EngineMods);
        var routes = _routes.Routes;
        if (routes.Length == 0)
        {
            return;
        }

        if (HasShapeMods)
        {
            Array.Clear(ShapeMods);
        }

        for (var i = 0; i < routes.Length; i++)
        {
            var r = routes[i];
            var v = s[(int)r.Source] * r.Amount;
            if (r.Kind == ModTargetKind.Engine)
            {
                if ((uint)r.Index < (uint)EngineMods.Length)
                {
                    EngineMods[r.Index] += v * ModRanges.Engine((EngineModTarget)r.Index);
                }
            }
            else if ((uint)r.Index < (uint)ShapeMods.Length)
            {
                ShapeMods[r.Index] += v * ModRanges.ShapeLive((ShapeLiveParam)(r.Index % ShapeLiveParamCount));
            }
        }
    }
}

/// <summary>Quellwerte, die der Audio-Thread pro Block für die UI veröffentlicht (Anzeige, Geometrie-Modulation).</summary>
public sealed class ModulationMonitor
{
    private readonly double[] _values = new double[ModulationState.SourceCount];

    public double Get(ModSource source) => Volatile.Read(ref _values[(int)source]);

    internal void Publish(double[] sources)
    {
        for (var i = 0; i < _values.Length; i++)
        {
            Volatile.Write(ref _values[i], sources[i]);
        }
    }
}
