using System.Diagnostics;
using PhosphorForge.Core.Dsp;
using PhosphorForge.Core.Infrastructure;

namespace PhosphorForge.Core.Engine;

/// <summary>
/// Erzeugt das XY-Stereosignal. <see cref="Render"/> läuft im Echtzeit-Audio-Thread:
/// keine Allokationen, keine Locks, kein LINQ, keine Exceptions.
/// Kommunikation: <see cref="Commands"/> (UI/MIDI → Audio), <see cref="SetScene"/> (atomarer Tausch),
/// <see cref="ScopeOutput"/> und <see cref="Meters"/> (Audio → UI).
/// </summary>
public sealed class SignalEngine
{
    public const double MinFrequency = 1.0;
    public const double MaxFrequency = 20000.0;

    private const double ParamSmoothingMs = 15.0;
    private const double FrequencySmoothingMs = 25.0;
    private const double GateSmoothingMs = 8.0;
    private const double DcCutoffHz = 5.0;
    private const float PeakDecayPerSecond = 1.5f;

    private CompiledScene _scene = EmptyScene.Instance;
    private CompiledScene? _pendingScene;

    private int _sampleRate;
    private double _phase;
    private SmoothedValue _frequency;
    private SmoothedValue _size;
    private SmoothedValue _volume;
    private SmoothedValue _gate;
    private DcBlocker _dcLeft;
    private DcBlocker _dcRight;
    private bool _swap;
    private bool _invertX;
    private bool _invertY;
    private bool _dcEnabled = true;
    private bool _limiterEnabled = true;
    private bool _monoCheck;

    private float _peakL;
    private float _peakR;
    private float _cpuLoad;
    private long _frames;

    public SignalEngine(int sampleRate = 48000, int commandCapacity = 4096, int scopeCapacity = 1 << 17)
    {
        Commands = new MpscQueue<EngineCommand>(commandCapacity);
        ScopeOutput = new SpscRingBuffer<ScopeSample>(scopeCapacity);
        _frequency = new SmoothedValue(220, FrequencySmoothingMs, sampleRate);
        _size = new SmoothedValue(0.8, ParamSmoothingMs, sampleRate);
        _volume = new SmoothedValue(0.8, ParamSmoothingMs, sampleRate);
        _gate = new SmoothedValue(1, GateSmoothingMs, sampleRate);
        Prepare(sampleRate);
    }

    /// <summary>Command-Queue UI/MIDI → Audio.</summary>
    public MpscQueue<EngineCommand> Commands { get; }

    /// <summary>Ausgegebene Samples für den Scope (Audio → UI).</summary>
    public SpscRingBuffer<ScopeSample> ScopeOutput { get; }

    public EngineMeters Meters { get; } = new();

    public int SampleRate => _sampleRate;

    /// <summary>Aktuell vom Audio-Thread benutzte Szene (Momentaufnahme).</summary>
    public CompiledScene CurrentScene => Volatile.Read(ref _scene);

    /// <summary>
    /// Bereitet die Engine auf eine Samplerate vor. Nur aufrufen, wenn kein Audio-Callback läuft
    /// (vor dem Start oder nach dem Stopp des Geräts).
    /// </summary>
    public void Prepare(int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 8000);
        _sampleRate = sampleRate;
        _frequency.Configure(FrequencySmoothingMs, sampleRate);
        _size.Configure(ParamSmoothingMs, sampleRate);
        _volume.Configure(ParamSmoothingMs, sampleRate);
        _gate.Configure(GateSmoothingMs, sampleRate);
        _dcLeft = new DcBlocker(DcCutoffHz, sampleRate);
        _dcRight = new DcBlocker(DcCutoffHz, sampleRate);
        _phase = 0;
        _peakL = 0;
        _peakR = 0;
        _cpuLoad = 0;
        _frames = 0;
        Meters.Reset();
    }

    /// <summary>Übergibt eine neue Szene. Thread-sicher; wird beim nächsten Block übernommen.</summary>
    public void SetScene(CompiledScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        Volatile.Write(ref _pendingScene, scene);
    }

    /// <summary>
    /// Setzt einen Parameter sofort ohne Glättung. Nur aufrufen, wenn kein Audio-Callback läuft
    /// (Initialisierung, Offline-Rendering).
    /// </summary>
    public void SetImmediate(EngineParam param, double value)
    {
        Apply(new EngineCommand(EngineCommandType.SetParam, param, value));
        _frequency.Snap(_frequency.Target);
        _size.Snap(_size.Target);
        _volume.Snap(_volume.Target);
        _gate.Snap(_gate.Target);
    }

    /// <inheritdoc cref="SetImmediate(EngineParam, double)"/>
    public void SetImmediate(EngineParam param, bool value) => SetImmediate(param, value ? 1.0 : 0.0);

    /// <summary>Rendert interleaved Stereo (L = X, R = Y). Länge muss gerade sein.</summary>
    /// <remarks>AggressiveOptimization: sofort voll optimiert kompilieren, damit kein Tier-Up (JIT-Allokation) im Callback passiert.</remarks>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public void Render(Span<float> interleaved)
    {
        var start = Stopwatch.GetTimestamp();
        var frames = interleaved.Length >> 1;

        DrainCommands();
        var pending = Interlocked.Exchange(ref _pendingScene, null);
        if (pending is not null)
        {
            _scene = pending;
        }

        var scene = _scene;
        var invRate = 1.0 / _sampleRate;
        var peakL = _peakL;
        var peakR = _peakR;

        for (var i = 0; i < frames; i++)
        {
            var freq = _frequency.Next();
            var size = (float)_size.Next();
            var gain = (float)(_volume.Next() * _gate.Next());

            scene.Sample(_phase, out var x, out var y);

            _phase += freq * invRate;
            if (_phase >= 1.0)
            {
                _phase -= Math.Floor(_phase);
            }

            x *= size;
            y *= size;

            if (_dcEnabled)
            {
                x = _dcLeft.Process(x);
                y = _dcRight.Process(y);
            }

            x *= gain;
            y *= gain;

            if (_limiterEnabled)
            {
                x = SoftClipper.Process(x);
                y = SoftClipper.Process(y);
            }
            else
            {
                x = Math.Clamp(x, -1f, 1f);
                y = Math.Clamp(y, -1f, 1f);
            }

            if (!float.IsFinite(x))
            {
                x = 0;
            }

            if (!float.IsFinite(y))
            {
                y = 0;
            }

            if (_swap)
            {
                (x, y) = (y, x);
            }

            if (_invertX)
            {
                x = -x;
            }

            if (_invertY)
            {
                y = -y;
            }

            if (_monoCheck)
            {
                var m = 0.5f * (x + y);
                x = m;
                y = m;
            }

            interleaved[2 * i] = x;
            interleaved[(2 * i) + 1] = y;

            var ax = Math.Abs(x);
            var ay = Math.Abs(y);
            if (ax > peakL)
            {
                peakL = ax;
            }

            if (ay > peakR)
            {
                peakR = ay;
            }

            // Scope bekommt das Ausgangssignal. Ist der Ring voll (UI hängt), wird verworfen – Audio hat Vorrang.
            ScopeOutput.TryWrite(new ScopeSample(x, y));
        }

        var blockSeconds = frames * invRate;
        var decay = MathF.Max(0f, 1f - (PeakDecayPerSecond * (float)blockSeconds));
        _peakL = peakL * decay;
        _peakR = peakR * decay;
        _frames += frames;

        var elapsed = Stopwatch.GetElapsedTime(start).TotalSeconds;
        var load = blockSeconds > 0 ? (float)(elapsed / blockSeconds) : 0f;
        _cpuLoad += (load - _cpuLoad) * 0.1f;
        Meters.Publish(peakL, peakR, _cpuLoad, _frames, load > 1f);
    }

    private void DrainCommands()
    {
        // Begrenzt, damit eine Command-Flut den Callback nicht blockieren kann.
        for (var n = 0; n < 1024 && Commands.TryDequeue(out var cmd); n++)
        {
            Apply(cmd);
        }
    }

    private void Apply(in EngineCommand cmd)
    {
        if (cmd.Type == EngineCommandType.ResetPhase)
        {
            _phase = 0;
            return;
        }

        var v = double.IsFinite(cmd.Value) ? cmd.Value : 0;
        var on = v >= 0.5;
        switch (cmd.Param)
        {
            case EngineParam.Frequency:
                _frequency.Target = Math.Clamp(v, MinFrequency, MaxFrequency);
                break;
            case EngineParam.ShapeSize:
                _size.Target = Math.Clamp(v, 0, 1);
                break;
            case EngineParam.MasterVolume:
                _volume.Target = Math.Clamp(v, 0, 1);
                break;
            case EngineParam.Gate:
                _gate.Target = on ? 1 : 0;
                break;
            case EngineParam.SwapXY:
                _swap = on;
                break;
            case EngineParam.InvertX:
                _invertX = on;
                break;
            case EngineParam.InvertY:
                _invertY = on;
                break;
            case EngineParam.DcBlocker:
                if (on && !_dcEnabled)
                {
                    _dcLeft.Reset();
                    _dcRight.Reset();
                }

                _dcEnabled = on;
                break;
            case EngineParam.Limiter:
                _limiterEnabled = on;
                break;
            case EngineParam.MonoCheck:
                _monoCheck = on;
                break;
        }
    }
}
