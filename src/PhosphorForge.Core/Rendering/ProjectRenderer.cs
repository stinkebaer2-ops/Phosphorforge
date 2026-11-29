using PhosphorForge.Core.Effects;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Modulation;
using PhosphorForge.Core.Project;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Timeline;

namespace PhosphorForge.Core.Rendering;

/// <summary>
/// Rendert ein Projekt offline (schneller als Echtzeit) mit einer eigenen <see cref="SignalEngine"/>:
/// gleiche Klangerzeugung wie live, Wiedergabe der Timeline ab Beat 0 ohne Loop und ohne Metronom.
/// Automation und Form-Modulation werden 120-mal pro Sekunde ausgewertet (live: ~30-mal).
/// Das übergebene Dokument gehört danach dem Renderer (Automation verändert die Szene).
/// </summary>
public sealed class ProjectRenderer
{
    /// <summary>Steuerrate für Automation und Form-Modulation (pro Sekunde).</summary>
    public const int ControlRate = 120;

    private readonly ProjectDocument _doc;
    private readonly List<GeometryRoute> _geometryRoutes = [];
    private readonly List<AutomationLane> _lanes;
    private readonly double[] _lastLaneValues;
    private readonly int _controlFrames;
    private IReadOnlyList<Guid> _partIds = [];
    private int _framesUntilControl;
    private long _framesRendered;

    public ProjectRenderer(ProjectDocument doc, int sampleRate, AudioClip? clip = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        _doc = doc;
        SampleRate = sampleRate;
        Engine = new SignalEngine(sampleRate);
        Engine.ClockSource = () => ClockStart + (_framesRendered / (double)SampleRate);
        _controlFrames = Math.Max(1, sampleRate / ControlRate);
        _lanes = [.. doc.Timeline.Lanes.Where(l => l.Enabled && l.Points.Count > 0)];
        foreach (var lane in _lanes)
        {
            lane.Sort();
        }

        _lastLaneValues = new double[_lanes.Count];
        Array.Fill(_lastLaneValues, double.NaN);
        Setup(clip);
    }

    /// <summary>Ortszeit beim ersten Sample (Sekunden seit Mitternacht) – für Uhren im Export.</summary>
    public double ClockStart { get; set; } = DateTime.Now.TimeOfDay.TotalSeconds;

    public SignalEngine Engine { get; }

    public int SampleRate { get; }

    public long FramesRendered => _framesRendered;

    /// <summary>
    /// Sinnvolle Länge: das Stück, wenn es Noten oder Automation hat; sonst die Audiodatei; sonst 10 s.
    /// </summary>
    public static double DefaultDurationSeconds(ProjectDocument doc, AudioClip? clip)
    {
        var t = doc.Timeline;
        var hasTimeline = t.Notes.Count > 0 || t.Lanes.Any(l => l.Enabled && l.Points.Count > 0);
        if (hasTimeline)
        {
            return Math.Max(0.1, t.LengthBeats * t.SecondsPerBeat);
        }

        if (clip is not null && doc.AudioTrack is { Enabled: true } track)
        {
            return Math.Max(0.1, clip.DurationSeconds + Math.Max(0, track.OffsetSeconds));
        }

        return 10;
    }

    /// <summary>Nächsten Block rendern (interleaved Stereo).</summary>
    public void Render(Span<float> interleaved)
    {
        while (interleaved.Length > 0)
        {
            if (_framesUntilControl <= 0)
            {
                Control();
                _framesUntilControl = _controlFrames;
            }

            var frames = Math.Min(_framesUntilControl, interleaved.Length / 2);
            Engine.Render(interleaved[..(frames * 2)]);
            interleaved = interleaved[(frames * 2)..];
            _framesUntilControl -= frames;
            _framesRendered += frames;
        }
    }

    /// <summary>
    /// Rendert <paramref name="seconds"/> Sekunden blockweise in <paramref name="sink"/>.
    /// Fortschritt 0..1; Abbruch über <paramref name="cancel"/>.
    /// </summary>
    public void RenderTo(double seconds, Action<ReadOnlySpan<float>> sink, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var total = (long)Math.Round(seconds * SampleRate);
        var buffer = new float[2 * 4096];
        long done = 0;
        var lastReport = -1.0;
        while (done < total)
        {
            cancel.ThrowIfCancellationRequested();
            var n = (int)Math.Min(4096, total - done);
            var span = buffer.AsSpan(0, n * 2);
            Render(span);
            sink(span);
            done += n;
            var p = (double)done / total;
            if (p - lastReport >= 0.005 || done == total)
            {
                progress?.Report(p);
                lastReport = p;
            }
        }
    }

    private void Setup(AudioClip? clip)
    {
        var e = Engine;
        var s = _doc.Signal;
        e.SetImmediate(EngineParam.Gate, 1);
        e.SetImmediate(EngineParam.Frequency, s.Frequency);
        e.SetImmediate(EngineParam.ShapeSize, s.ShapeSize);
        e.SetImmediate(EngineParam.MasterVolume, s.Volume);
        e.SetImmediate(EngineParam.Oversampling, s.Oversampling is 1 or 2 or 4 ? s.Oversampling : 2);
        e.SetImmediate(EngineParam.SwapXY, s.SwapXY);
        e.SetImmediate(EngineParam.InvertX, s.InvertX);
        e.SetImmediate(EngineParam.InvertY, s.InvertY);
        e.SetImmediate(EngineParam.DcBlocker, s.DcBlocker);
        e.SetImmediate(EngineParam.Limiter, s.Limiter);
        e.SetImmediate(EngineParam.MonoCheck, false);

        var y = _doc.Synth;
        e.SetImmediate(EngineParam.Drone, y.Drone);
        e.SetImmediate(EngineParam.VoiceLimit, Math.Clamp(y.VoiceLimit, 1, 8));
        e.SetImmediate(EngineParam.VoiceMix, y.TimeSlice);
        e.SetImmediate(EngineParam.SliceMs, y.SliceMs);
        e.SetImmediate(EngineParam.Attack, y.AttackMs / 1000);
        e.SetImmediate(EngineParam.Decay, y.DecayMs / 1000);
        e.SetImmediate(EngineParam.Sustain, y.Sustain);
        e.SetImmediate(EngineParam.Release, y.ReleaseMs / 1000);
        e.SetImmediate(EngineParam.Glide, y.GlideMs / 1000);
        e.SetImmediate(EngineParam.GlideLegato, y.GlideLegato);
        e.SetImmediate(EngineParam.Unison, Math.Clamp(y.Unison, 1, 4));
        e.SetImmediate(EngineParam.UnisonDetune, y.UnisonDetune);
        e.SetImmediate(EngineParam.VelocitySensitivity, y.VelocitySensitivity);
        e.SetImmediate(EngineParam.PitchBendRange, y.PitchBendRange);

        var m = _doc.Modulation;
        for (var i = 0; i < Math.Min(m.Lfos.Count, ModulationState.LfoCount); i++)
        {
            var l = m.Lfos[i];
            Send(EngineCommand.SetIndexed(EngineParam.LfoRate, i, l.Rate));
            Send(EngineCommand.SetIndexed(EngineParam.LfoShape, i, (int)l.Shape));
            Send(EngineCommand.SetIndexed(EngineParam.LfoPhase, i, l.Phase));
            Send(EngineCommand.SetIndexed(EngineParam.LfoBipolar, i, l.Bipolar ? 1 : 0));
        }

        for (var i = 0; i < Math.Min(m.Macros.Count, ModulationState.MacroCount); i++)
        {
            Send(EngineCommand.SetIndexed(EngineParam.Macro, i, Math.Clamp(m.Macros[i].Value, 0, 1)));
        }

        Send(new EngineCommand(EngineCommandType.ResetLfos, default, 0));
        foreach (var r in m.Routes)
        {
            if (r.Engine is null && r.Key is { } key && !ModRanges.TryGetLiveParam(key, out _))
            {
                _geometryRoutes.Add(new GeometryRoute(r.Source, r.ShapeId, key, r.Amount));
            }
        }

        e.SetMasterEffects(EffectChain.Create(_doc.MasterEffects, SampleRate, master: true));

        var t = _doc.Timeline;
        e.SetImmediate(EngineParam.Bpm, Math.Clamp(t.Bpm, 20, 400));
        e.SetImmediate(EngineParam.BeatsPerBar, Math.Clamp(t.BeatsPerBar, 1, 16));
        e.SetImmediate(EngineParam.LoopEnabled, false);
        e.SetImmediate(EngineParam.SongEnd, Math.Max(1, t.LengthBeats));
        e.SetImmediate(EngineParam.Metronome, false);
        e.SetSequence(CompiledSequence.Create(t.Notes, Math.Max(1, t.LengthBeats)));

        if (clip is not null && _doc.AudioTrack is { } track)
        {
            e.SetAudioClip(clip);
            e.SetImmediate(EngineParam.TrackEnabled, track.Enabled);
            e.SetImmediate(EngineParam.TrackGain, track.Gain);
            e.SetImmediate(EngineParam.TrackReplace, track.Replace);
            e.SetImmediate(EngineParam.TrackOffset, track.OffsetSeconds);
        }

        Send(new EngineCommand(EngineCommandType.TransportPlay, default, 0));

        // Automation am Beat 0 vor der ersten Szene anwenden, damit der Anfang stimmt.
        ApplyAutomation(0);
        Compile(SceneCompileMode.Initial);
    }

    private enum SceneCompileMode
    {
        Initial,
        Update,
    }

    private void Control()
    {
        var beat = Engine.Transport.Position;
        var sceneChanged = ApplyAutomation(beat);
        if (sceneChanged || _geometryRoutes.Count > 0)
        {
            Compile(SceneCompileMode.Update);
        }
    }

    /// <summary>Automation an <paramref name="beat"/> anwenden. true = Form-Parameter geändert (neu kompilieren).</summary>
    private bool ApplyAutomation(double beat)
    {
        var sceneChanged = false;
        for (var i = 0; i < _lanes.Count; i++)
        {
            var lane = _lanes[i];
            if (lane.Evaluate(beat) is not { } raw)
            {
                continue;
            }

            var v = Math.Clamp(raw, 0, 1);
            if (v == _lastLaneValues[i])
            {
                continue;
            }

            _lastLaneValues[i] = v;
            if (lane.Kind == AutomationTargetKind.ShapeParam)
            {
                sceneChanged |= Automation.ApplyToScene(_doc.Scene, lane, v);
            }
            else if (Automation.ToEngineCommand(lane, v) is { } cmd)
            {
                Send(cmd);
            }
        }

        return sceneChanged;
    }

    private void Compile(SceneCompileMode mode)
    {
        var source = _geometryRoutes.Count > 0
            ? GeometryModulation.Apply(_doc.Scene, _geometryRoutes, s => Engine.ModMonitor.Get(s))
            : _doc.Scene;
        var result = SceneCompiler.Compile(source);
        Engine.SetScene(result.Scene);
        if (mode == SceneCompileMode.Initial || !result.PartShapeIds.SequenceEqual(_partIds))
        {
            _partIds = result.PartShapeIds;
            SendLiveRoutes();
        }
    }

    private void SendLiveRoutes()
    {
        var routes = new List<ModRoute>();
        foreach (var r in _doc.Modulation.Routes)
        {
            if (r.Engine is { } et)
            {
                routes.Add(new ModRoute(r.Source, ModTargetKind.Engine, (int)et, r.Amount));
            }
            else if (r.Key is { } key && ModRanges.TryGetLiveParam(key, out var live))
            {
                var part = IndexOf(_partIds, r.ShapeId);
                if (part >= 0 && part < ModulationState.MaxLiveShapes)
                {
                    routes.Add(new ModRoute(r.Source, ModTargetKind.ShapeLive, (part * ModulationState.ShapeLiveParamCount) + (int)live, r.Amount));
                }
            }
        }

        Engine.Modulation.SetRoutes(new ModRouteTable(routes));
    }

    private static int IndexOf(IReadOnlyList<Guid> ids, Guid id)
    {
        for (var i = 0; i < ids.Count; i++)
        {
            if (ids[i] == id)
            {
                return i;
            }
        }

        return -1;
    }

    private void Send(EngineCommand c)
    {
        // Die Warteschlange (4096 Plätze) wird bei jedem Render-Aufruf geleert; pro Steuerschritt kommen nur wenige Befehle.
        if (!Engine.Commands.TryEnqueue(c))
        {
            throw new InvalidOperationException("Befehlswarteschlange der Offline-Engine ist voll.");
        }
    }
}
