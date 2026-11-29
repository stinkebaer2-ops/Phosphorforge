using System.Diagnostics;
using PhosphorForge.Core.Dsp;
using PhosphorForge.Core.Effects;
using PhosphorForge.Core.Infrastructure;
using PhosphorForge.Core.Modulation;
using PhosphorForge.Core.Synth;
using PhosphorForge.Core.Timeline;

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
    private CompiledScene? _fadeFrom;
    private double _fadePos = 1;
    private double _fadeStep = 1;
    private double _crossfadeMs = 12;
    private int _oversampling = 2;
    private double _time;
    private double _clock;
    private SampleContext _context;
    private readonly HalfbandDecimator _decX1 = new();
    private readonly HalfbandDecimator _decY1 = new();
    private readonly HalfbandDecimator _decX2 = new();
    private readonly HalfbandDecimator _decY2 = new();

    private int _sampleRate;
    private double _phase;
    private SmoothedValue _frequency;
    private SmoothedValue _size;
    private SmoothedValue _volume;
    private SmoothedValue _gate;
    private SmoothedValue _drone;
    private double _droneNote = 57;
    private double _droneNoteFreq = -1;

    // Synth: Stimmen werden von der Engine abgetastet (Szene × Stimme × Unisono).
    private const double AmpEpsilon = 1e-5;
    private readonly PolySynth _synth = new();
    private readonly ModulationState _mod = new();
    private EffectChain _master = EffectChain.Empty;
    private readonly Sequencer _seq = new();
    private EffectChain? _pendingMaster;
    private readonly SynthVoice[] _voiceArray;
    private double _sliceMs = 2;
    private int _sliceSamples = 96;
    private int _sliceCounter;
    private int _slot;
    private DcBlocker _dcLeft;
    private DcBlocker _dcRight;
    private bool _swap;
    private bool _invertX;
    private bool _invertY;
    private bool _dcEnabled = true;
    private bool _limiterEnabled = true;
    private bool _monoCheck;
    private AudioClip? _clip;
    private bool _trackEnabled = true;
    private double _trackGain = 1;
    private bool _trackReplace;
    private double _trackOffset;
    private SpscRingBuffer<ScopeSample>? _recorder;
    private long _recordDropped;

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
        _drone = new SmoothedValue(1, GateSmoothingMs, sampleRate);
        _voiceArray = [.. _synth.Voices];
        _context.ShapeMods = _mod.ShapeMods;
        Prepare(sampleRate);
    }

    /// <summary>Command-Queue UI/MIDI → Audio.</summary>
    public MpscQueue<EngineCommand> Commands { get; }

    /// <summary>Ausgegebene Samples für den Scope (Audio → UI).</summary>
    public SpscRingBuffer<ScopeSample> ScopeOutput { get; }

    public EngineMeters Meters { get; } = new();

    /// <summary>Stimmenverwaltung. Nur im Audio-Thread oder ohne laufenden Callback benutzen (Tests, Offline).</summary>
    public PolySynth Synth => _synth;

    /// <summary>Modulation (LFOs, Makros, Matrix). Routen über <see cref="ModulationState.SetRoutes"/> (thread-sicher).</summary>
    public ModulationState Modulation => _mod;

    /// <summary>Aktuelle Quellwerte für die UI (pro Block aktualisiert).</summary>
    public ModulationMonitor ModMonitor { get; } = new();

    /// <summary>Abspielposition und -zustand für die UI (pro Block aktualisiert).</summary>
    public TransportState Transport { get; } = new();

    /// <summary>Neue Notenfolge (Piano-Roll). Thread-sicher.</summary>
    public void SetSequence(CompiledSequence sequence) => _seq.SetSequence(sequence);

    /// <summary>Thread-sicher: Audiodatei-Spur setzen (null = keine). Sie läuft synchron zum Transport.</summary>
    public void SetAudioClip(AudioClip? clip) => Volatile.Write(ref _clip, clip);

    public AudioClip? AudioClip => Volatile.Read(ref _clip);

    /// <summary>
    /// Thread-sicher: Aufnahme-Abgriff setzen (null = aus). Bekommt das Ausgangssignal ohne Metronom-Klick.
    /// Ist der Ring voll, werden Frames verworfen und gezählt.
    /// </summary>
    public void SetRecorder(SpscRingBuffer<ScopeSample>? ring) => Volatile.Write(ref _recorder, ring);

    /// <summary>Bei der Aufnahme verworfene Frames (Ring voll).</summary>
    public long RecordDroppedFrames => Interlocked.Read(ref _recordDropped);

    public int SampleRate => _sampleRate;

    /// <summary>
    /// Liefert die Ortszeit (Sekunden seit Mitternacht) für die Formelvariable <c>clock</c>; wird einmal pro
    /// Block gelesen und dann sampleweise fortgeschrieben. Offline-Rendering setzt eine feste Startzeit.
    /// </summary>
    public Func<double> ClockSource { get; set; } = static () => DateTime.Now.TimeOfDay.TotalSeconds;

    /// <summary>Aktueller Oversampling-Faktor (1, 2, 4).</summary>
    public int Oversampling => _oversampling;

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
        _drone.Configure(GateSmoothingMs, sampleRate);
        _synth.Prepare(sampleRate);
        _seq.Prepare(sampleRate);
        _slot = 0;
        _sliceCounter = 0;
        _dcLeft = new DcBlocker(DcCutoffHz, sampleRate);
        _dcRight = new DcBlocker(DcCutoffHz, sampleRate);
        _phase = 0;
        _time = 0;
        _fadeFrom = null;
        _fadePos = 1;
        _decX1.Reset();
        _decY1.Reset();
        _decX2.Reset();
        _decY2.Reset();
        _peakL = 0;
        _peakR = 0;
        _cpuLoad = 0;
        _frames = 0;
        Meters.Reset();
    }

    /// <summary>
    /// Neue Master-Effektkette (mit der Ausgabe-Samplerate gebaut). Thread-sicher; beim Tausch übernimmt
    /// die neue Kette die Zustände gleicher Effekte (Filter, Echo-Puffer), damit nichts knackt.
    /// </summary>
    public void SetMasterEffects(EffectChain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);
        Volatile.Write(ref _pendingMaster, chain);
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
        _drone.Snap(_drone.Target);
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
        _clock = ClockSource() % 86400;

        DrainCommands();
        var pending = Interlocked.Exchange(ref _pendingScene, null);
        if (pending is not null)
        {
            BeginSceneChange(pending);
        }

        var pendingMaster = Interlocked.Exchange(ref _pendingMaster, null);
        if (pendingMaster is not null)
        {
            pendingMaster.AdoptState(_master);
            _master = pendingMaster;
        }

        var master = _master;
        var clip = Volatile.Read(ref _clip);
        var useClip = clip is not null && _trackEnabled;
        var recorder = Volatile.Read(ref _recorder);

        var invRate = 1.0 / _sampleRate;
        var os = _oversampling;
        var invInternalRate = invRate / os;
        _sliceSamples = Math.Max(1, (int)(_sliceMs * 0.001 * _sampleRate * os));
        var peakL = _peakL;
        var peakR = _peakR;

        for (var i = 0; i < frames; i++)
        {
            var freq = _frequency.Next();
            var size = (float)_size.Next();
            var gain = (float)(_volume.Next() * _gate.Next());
            var drone = _drone.Next();
            if (freq != _droneNoteFreq)
            {
                _droneNoteFreq = freq;
                _droneNote = PolySynth.FrequencyToNote(freq);
            }

            // Modulation (einmal pro Frame): Quellen → Matrix → Live-Ziele.
            var hasLead = _synth.TryGetLeadVoice(out var leadVel, out var leadEnv, out var leadPitch);
            _mod.Tick(invRate, leadVel, leadEnv, hasLead ? leadPitch : _droneNote, _synth.PitchBend / Math.Max(_synth.PitchBendRange, 1e-9));
            var mods = _mod.EngineMods;
            var modPitch = mods[(int)EngineModTarget.Pitch];
            _synth.ModPitch = modPitch;
            var droneFreq = modPitch == 0 ? freq : Math.Clamp(freq * Math.Pow(2, modPitch / 12.0), MinFrequency, MaxFrequency);
            var src = _mod.Sources;
            for (var l = 0; l < ModulationState.LfoCount; l++)
            {
                _context.Lfo[l] = src[(int)ModSource.Lfo1 + l];
            }

            for (var m = 0; m < ModulationState.MacroCount; m++)
            {
                _context.Macro[m] = src[(int)ModSource.Macro1 + m];
            }

            _context.HasShapeMods = _mod.HasShapeMods;

            var click = _seq.Tick(_synth); // Noten der Sequenz vor dem Synth-Tick, damit sie in diesem Frame starten
            _synth.Tick();
            float x;
            float y;
            if (os == 1)
            {
                Generate(droneFreq, drone, _droneNote, invInternalRate, out x, out y);
            }
            else
            {
                Generate(droneFreq, drone, _droneNote, invInternalRate, out var x0, out var y0);
                Generate(droneFreq, drone, _droneNote, invInternalRate, out var x1, out var y1);
                if (os == 2)
                {
                    x = (float)_decX1.Process(x0, x1);
                    y = (float)_decY1.Process(y0, y1);
                }
                else
                {
                    Generate(droneFreq, drone, _droneNote, invInternalRate, out var x2, out var y2);
                    Generate(droneFreq, drone, _droneNote, invInternalRate, out var x3, out var y3);
                    var xa = _decX1.Process(x0, x1);
                    var ya = _decY1.Process(y0, y1);
                    var xb = _decX1.Process(x2, x3);
                    var yb = _decY1.Process(y2, y3);
                    x = (float)_decX2.Process(xa, xb);
                    y = (float)_decY2.Process(ya, yb);
                }
            }

            // Audiodatei-Spur (synchron zur Transport-Position, nur während der Wiedergabe).
            if (useClip && _seq.IsPlaying)
            {
                clip!.Sample((_seq.Position * 60.0 / _seq.Bpm) - _trackOffset, out var tx, out var ty);
                var tg = (float)_trackGain;
                if (_trackReplace)
                {
                    x = tx * tg;
                    y = ty * tg;
                }
                else
                {
                    x += tx * tg;
                    y += ty * tg;
                }
            }

            // Master-Effekte (Ausgaberate).
            if (!master.IsEmpty)
            {
                master.Process(ref x, ref y, 0, in _context);
            }

            // Gesamtbild-Transform aus der Modulation (Drehen, Skalieren, Verschieben).
            var mRot = mods[(int)EngineModTarget.Rotation];
            var mScale = mods[(int)EngineModTarget.Scale];
            if (mRot != 0 || mScale != 0)
            {
                var a = mRot * (Math.PI / 180);
                var sc = 1 + mScale;
                Dsp.FastMath.SinCos(a, out var sa, out var ca);
                var c = (float)(ca * sc);
                var s = (float)(sa * sc);
                (x, y) = ((x * c) - (y * s), (x * s) + (y * c));
            }

            x += (float)mods[(int)EngineModTarget.OffsetX];
            y += (float)mods[(int)EngineModTarget.OffsetY];

            var modSize = mods[(int)EngineModTarget.Size];
            var modVolume = mods[(int)EngineModTarget.Volume];
            if (modSize != 0)
            {
                size *= (float)Math.Clamp(1 + modSize, 0, 2);
            }

            if (modVolume != 0)
            {
                gain *= (float)Math.Clamp(1 + modVolume, 0, 2);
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
            var rx = x;
            var ry = y;
            if (click != 0)
            {
                // Metronom: auf beiden Kanälen gleich (erscheint kurz als Diagonale), nicht im Export/in der Aufnahme.
                x += click;
                y += click;
            }

            FinishSample(ref x, ref y);
            if (recorder is not null)
            {
                if (click != 0)
                {
                    FinishSample(ref rx, ref ry);
                }
                else
                {
                    rx = x;
                    ry = y;
                }

                if (!recorder.TryWrite(new ScopeSample(rx, ry)))
                {
                    _recordDropped++;
                }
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
        ModMonitor.Publish(_mod.Sources);
        Transport.Publish(_seq.Position, _seq.IsPlaying);
    }

    /// <summary>Ausgangsstufe: Limiter/Begrenzung, NaN-Schutz, Tauschen/Invertieren, Mono-Prüfung.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private void FinishSample(ref float x, ref float y)
    {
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
    }

    /// <summary>
    /// Ein internes Sample (ggf. überabgetastet): Dauerton + alle klingenden Stimmen (inkl. Unisono)
    /// abtasten und mischen, Szenen-Überblendung, Phasen und Zeit fortschalten.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private void Generate(double droneFreq, double droneAmp, double droneNote, double invInternalRate, out float x, out float y)
    {
        _context.Time = _time;
        _context.Clock = _clock;
        var voices = _voiceArray;
        var unison = _synth.Unison;
        var invUnison = 1f / unison;
        var bend = _synth.PitchBend;

        if (_synth.MixMode == VoiceMixMode.TimeSlice)
        {
            // Zeitscheiben: nur die aktuelle Quelle zeichnen; Slot 0 = Dauerton, 1..8 = Stimmen.
            if (--_sliceCounter <= 0 || SlotAmplitude(_slot, droneAmp) <= AmpEpsilon)
            {
                _sliceCounter = _sliceSamples;
                var next = _slot;
                for (var n = 0; n <= PolySynth.MaxVoices; n++)
                {
                    next = next >= PolySynth.MaxVoices ? 0 : next + 1;
                    if (SlotAmplitude(next, droneAmp) > AmpEpsilon)
                    {
                        break;
                    }
                }

                _slot = next;
            }

            var amp = SlotAmplitude(_slot, droneAmp);
            if (amp <= AmpEpsilon)
            {
                x = 0;
                y = 0;
            }
            else if (_slot == 0)
            {
                SampleScene(_phase, droneFreq, droneNote, 1, droneAmp, out x, out y);
                x *= (float)amp;
                y *= (float)amp;
            }
            else
            {
                var v = voices[_slot - 1];
                float vx = 0, vy = 0;
                for (var k = 0; k < unison; k++)
                {
                    SampleScene(v.Phases[k], v.Frequencies[k], v.Pitch + bend, v.Velocity, v.Envelope.Level, out var sx, out var sy);
                    vx += sx;
                    vy += sy;
                }

                x = vx * invUnison * (float)amp;
                y = vy * invUnison * (float)amp;
            }
        }
        else
        {
            // Summe: wie ein echter Akkord. Normiert, sobald die Summe der Pegel 1 übersteigt.
            double ax = 0, ay = 0, total = 0;
            if (droneAmp > AmpEpsilon)
            {
                SampleScene(_phase, droneFreq, droneNote, 1, droneAmp, out var sx, out var sy);
                ax += sx * droneAmp;
                ay += sy * droneAmp;
                total += droneAmp;
            }

            for (var i = 0; i < voices.Length; i++)
            {
                var v = voices[i];
                var amp = v.Amplitude;
                if (amp <= AmpEpsilon)
                {
                    continue;
                }

                float vx = 0, vy = 0;
                for (var k = 0; k < unison; k++)
                {
                    SampleScene(v.Phases[k], v.Frequencies[k], v.Pitch + bend, v.Velocity, v.Envelope.Level, out var sx, out var sy);
                    vx += sx;
                    vy += sy;
                }

                ax += vx * invUnison * amp;
                ay += vy * invUnison * amp;
                total += amp;
            }

            var norm = total > 1 ? 1.0 / total : 1.0;
            x = (float)(ax * norm);
            y = (float)(ay * norm);
        }

        // Phasen fortschalten (alle Quellen, damit die Tonhöhe auch außerhalb ihrer Zeitscheibe stimmt).
        _phase += droneFreq * invInternalRate;
        if (_phase >= 1.0)
        {
            _phase -= Math.Floor(_phase);
        }

        for (var i = 0; i < voices.Length; i++)
        {
            var v = voices[i];
            if (!v.IsActive)
            {
                continue;
            }

            for (var k = 0; k < unison; k++)
            {
                var p = v.Phases[k] + (v.Frequencies[k] * invInternalRate);
                v.Phases[k] = p >= 1.0 ? p - Math.Floor(p) : p;
            }
        }

        if (_fadeFrom is not null)
        {
            _fadePos += _fadeStep;
            if (_fadePos >= 1)
            {
                _fadePos = 1;
                _fadeFrom = null;
            }
        }

        _time += invInternalRate;
        _clock += invInternalRate;
    }

    private double SlotAmplitude(int slot, double droneAmp) => slot == 0 ? droneAmp : _voiceArray[slot - 1].Amplitude;

    /// <summary>Szene (mit laufender Überblendung) an einer Phase abtasten; NaN/∞ werden zu 0.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private void SampleScene(double phase, double freq, double note, double velocity, double env, out float x, out float y)
    {
        _context.Freq = freq;
        _context.Note = note;
        _context.Velocity = velocity;
        _context.Env = env;
        _scene.Sample(phase, ref _context, out x, out y);
        // NaN/∞ aus Formeln dürfen nie in Filterzustände gelangen (würden sie dauerhaft vergiften).
        if (!float.IsFinite(x))
        {
            x = 0;
        }

        if (!float.IsFinite(y))
        {
            y = 0;
        }

        if (_fadeFrom is not null)
        {
            _fadeFrom.Sample(phase, ref _context, out var ox, out var oy);
            ox = float.IsFinite(ox) ? ox : 0;
            oy = float.IsFinite(oy) ? oy : 0;
            var f = (float)_fadePos;
            x = ox + ((x - ox) * f);
            y = oy + ((y - oy) * f);
        }
    }

    private void BeginSceneChange(CompiledScene next)
    {
        var fadeSamples = _crossfadeMs * 0.001 * _sampleRate * _oversampling;
        if (fadeSamples < 1 || ReferenceEquals(_scene, EmptyScene.Instance))
        {
            _scene = next;
            _fadeFrom = null;
            _fadePos = 1;
            return;
        }

        // Läuft noch eine Überblendung, wird von der aktuellen Zielszene weiter geblendet.
        _fadeFrom = _scene;
        _scene = next;
        _fadePos = 0;
        _fadeStep = 1.0 / fadeSamples;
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
        switch (cmd.Type)
        {
            case EngineCommandType.ResetPhase:
                _phase = 0;
                return;
            case EngineCommandType.NoteOn:
                _synth.NoteOn(cmd.Note, double.IsFinite(cmd.Value) ? cmd.Value : 0);
                return;
            case EngineCommandType.NoteOff:
                _synth.NoteOff(cmd.Note);
                return;
            case EngineCommandType.AllNotesOff:
                _synth.AllNotesOff(cmd.Value >= 0.5);
                return;
            case EngineCommandType.PitchBend:
                _synth.SetPitchBend(double.IsFinite(cmd.Value) ? cmd.Value : 0);
                return;
            case EngineCommandType.ResetLfos:
                _mod.ResetPhases();
                return;
            case EngineCommandType.TransportPlay:
                _seq.Play();
                return;
            case EngineCommandType.TransportPause:
                _seq.Pause(_synth);
                return;
            case EngineCommandType.TransportSeek:
                _seq.Seek(cmd.Value, _synth);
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
            case EngineParam.Oversampling:
                var os = v >= 3 ? 4 : (v >= 1.5 ? 2 : 1);
                if (os != _oversampling)
                {
                    _oversampling = os;
                    _decX1.Reset();
                    _decY1.Reset();
                    _decX2.Reset();
                    _decY2.Reset();
                }

                break;
            case EngineParam.SceneCrossfadeMs:
                _crossfadeMs = Math.Clamp(v, 0, 500);
                break;
            case EngineParam.Drone:
                _drone.Target = on ? 1 : 0;
                break;
            case EngineParam.VoiceLimit:
                _synth.SetVoiceLimit((int)Math.Round(v));
                break;
            case EngineParam.VoiceMix:
                _synth.MixMode = on ? VoiceMixMode.TimeSlice : VoiceMixMode.Sum;
                break;
            case EngineParam.SliceMs:
                _sliceMs = Math.Clamp(v, 0.1, 50);
                break;
            case EngineParam.Attack:
                _synth.SetAdsr(attack: v);
                break;
            case EngineParam.Decay:
                _synth.SetAdsr(decay: v);
                break;
            case EngineParam.Sustain:
                _synth.SetAdsr(sustain: v);
                break;
            case EngineParam.Release:
                _synth.SetAdsr(release: v);
                break;
            case EngineParam.Glide:
                _synth.SetGlide(v);
                break;
            case EngineParam.GlideLegato:
                _synth.LegatoGlideOnly = on;
                break;
            case EngineParam.Unison:
                _synth.SetUnison((int)Math.Round(v), _synth.UnisonDetuneCents);
                break;
            case EngineParam.UnisonDetune:
                _synth.SetUnison(_synth.Unison, v);
                break;
            case EngineParam.VelocitySensitivity:
                _synth.VelocitySensitivity = Math.Clamp(v, 0, 1);
                break;
            case EngineParam.PitchBendRange:
                _synth.PitchBendRange = Math.Clamp(v, 0, 24);
                break;
            case EngineParam.SustainPedal:
                _synth.SetSustainPedal(on);
                break;
            case EngineParam.Macro:
                _mod.SetMacro(cmd.Note, v);
                break;
            case EngineParam.ModWheel:
                _mod.ModWheel = Math.Clamp(v, 0, 1);
                break;
            case EngineParam.LfoRate:
                _mod.LfoAt(cmd.Note).Rate = Math.Clamp(v, 0, 100);
                break;
            case EngineParam.LfoShape:
                _mod.LfoAt(cmd.Note).Shape = (LfoShape)Math.Clamp((int)v, 0, (int)LfoShape.SmoothRandom);
                break;
            case EngineParam.LfoPhase:
                _mod.LfoAt(cmd.Note).PhaseOffset = v - Math.Floor(v);
                break;
            case EngineParam.LfoBipolar:
                _mod.LfoAt(cmd.Note).Bipolar = on;
                break;
            case EngineParam.Bpm:
                _seq.Bpm = Math.Clamp(v, 20, 400);
                break;
            case EngineParam.BeatsPerBar:
                _seq.BeatsPerBar = Math.Clamp((int)Math.Round(v), 1, 16);
                break;
            case EngineParam.LoopEnabled:
                _seq.LoopEnabled = on;
                break;
            case EngineParam.LoopStart:
                _seq.LoopStart = Math.Max(0, v);
                break;
            case EngineParam.LoopEnd:
                _seq.LoopEnd = Math.Max(0, v);
                break;
            case EngineParam.SongEnd:
                _seq.EndBeat = Math.Max(0, v);
                break;
            case EngineParam.Metronome:
                _seq.MetronomeEnabled = on;
                break;
            case EngineParam.MetronomeVolume:
                _seq.MetronomeVolume = Math.Clamp(v, 0, 1);
                break;
            case EngineParam.TrackEnabled:
                _trackEnabled = on;
                break;
            case EngineParam.TrackGain:
                _trackGain = Math.Clamp(v, 0, 2);
                break;
            case EngineParam.TrackReplace:
                _trackReplace = on;
                break;
            case EngineParam.TrackOffset:
                _trackOffset = double.IsFinite(v) ? v : 0;
                break;
        }
    }
}
