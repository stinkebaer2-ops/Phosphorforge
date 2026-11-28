using PhosphorForge.Core.Synth;

namespace PhosphorForge.Core.Timeline;

/// <summary>Ein Noten-Ereignis der kompilierten Sequenz.</summary>
public readonly record struct SequenceEvent(double Beat, int Note, double Velocity, bool On);

/// <summary>
/// Unveränderliche, sortierte Ereignisliste für den Audio-Thread (aus der Piano-Roll gebaut).
/// Bei gleichem Zeitpunkt kommen Note-Offs vor Note-Ons, damit wiederholte Töne neu anschlagen.
/// </summary>
public sealed class CompiledSequence
{
    public static CompiledSequence Empty { get; } = new([], 0);

    public CompiledSequence(SequenceEvent[] events, double lengthBeats)
    {
        Events = events;
        LengthBeats = lengthBeats;
    }

    public SequenceEvent[] Events { get; }

    public double LengthBeats { get; }

    public static CompiledSequence Create(IEnumerable<NoteEvent> notes, double lengthBeats)
    {
        var list = new List<SequenceEvent>();
        foreach (var n in notes)
        {
            if (n.Length <= 0 || (uint)n.Note > 127 || !double.IsFinite(n.Start))
            {
                continue;
            }

            list.Add(new SequenceEvent(n.Start, n.Note, Math.Clamp(n.Velocity, 0.01, 1), true));
            list.Add(new SequenceEvent(n.End, n.Note, 0, false));
        }

        list.Sort((a, b) => a.Beat != b.Beat ? a.Beat.CompareTo(b.Beat) : a.On.CompareTo(b.On));
        return new CompiledSequence([.. list], lengthBeats);
    }

    /// <summary>Index des ersten Ereignisses mit Beat &gt;= <paramref name="beat"/>.</summary>
    public int FirstAtOrAfter(double beat)
    {
        int lo = 0, hi = Events.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) >> 1;
            if (Events[mid].Beat < beat)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        return lo;
    }
}

/// <summary>
/// Transport + Sequenzer im Audio-Thread: Position in Beats, Tempo, Loop, Noten an den Synth,
/// Metronom-Klick. Wird einmal pro Ausgabe-Frame getickt. Keine Allokation.
/// </summary>
public sealed class Sequencer
{
    private readonly bool[] _sounding = new bool[128];
    private CompiledSequence _sequence = CompiledSequence.Empty;
    private CompiledSequence? _pending;
    private int _cursor;

    // Metronom: kurzer Sinus-Klick, Downbeat höher.
    private double _clickPhase;
    private double _clickFreq;
    private double _clickEnv;
    private double _clickDecay;
    private int _sampleRate = 48000;

    public bool IsPlaying { get; private set; }

    public double Position { get; private set; }

    public double Bpm { get; set; } = 120;

    public int BeatsPerBar { get; set; } = 4;

    public bool LoopEnabled { get; set; } = true;

    public double LoopStart { get; set; }

    public double LoopEnd { get; set; } = 16;

    /// <summary>Am Ende anhalten (ohne Loop). 0 = Länge der Sequenz.</summary>
    public double EndBeat { get; set; }

    public bool MetronomeEnabled { get; set; }

    public double MetronomeVolume { get; set; } = 0.3;

    public void Prepare(int sampleRate)
    {
        _sampleRate = sampleRate;
        _clickDecay = Math.Exp(-1.0 / (0.012 * sampleRate)); // ~12 ms Abklingzeit
        _clickEnv = 0;
    }

    /// <summary>Thread-sicher: neue Sequenz wird beim nächsten Tick übernommen.</summary>
    public void SetSequence(CompiledSequence sequence) => Volatile.Write(ref _pending, sequence ?? CompiledSequence.Empty);

    public void Play() => IsPlaying = true;

    public void Pause(PolySynth synth)
    {
        IsPlaying = false;
        ReleaseAll(synth);
    }

    public void Seek(double beat, PolySynth synth)
    {
        Position = Math.Max(0, double.IsFinite(beat) ? beat : 0);
        _cursor = _sequence.FirstAtOrAfter(Position);
        ReleaseAll(synth);
    }

    /// <summary>Einen Frame weiter. Liefert das Metronom-Signal (wird auf beide Kanäle addiert).</summary>
    public float Tick(PolySynth synth)
    {
        var pending = Interlocked.Exchange(ref _pending, null);
        if (pending is not null)
        {
            _sequence = pending;
            _cursor = pending.FirstAtOrAfter(Position);
            ReleaseAll(synth); // Noten, die es nicht mehr gibt, dürfen nicht hängen bleiben
        }

        if (IsPlaying)
        {
            var step = Bpm / 60.0 / _sampleRate;
            var from = Position;
            var to = from + step;
            var loopOk = LoopEnabled && LoopEnd > LoopStart + 1e-6;
            if (loopOk && from < LoopEnd && to >= LoopEnd)
            {
                Fire(from, LoopEnd, synth);
                ReleaseAll(synth);
                var over = to - LoopEnd;
                Position = LoopStart + over;
                _cursor = _sequence.FirstAtOrAfter(LoopStart);
                Fire(LoopStart, Position, synth);
                Click(LoopStart, Position, atStart: true);
            }
            else
            {
                Fire(from, to, synth);
                Click(from, to, atStart: from == 0);
                Position = to;
                var end = EndBeat > 0 ? EndBeat : _sequence.LengthBeats;
                if (!loopOk && end > 0 && Position >= end)
                {
                    IsPlaying = false;
                    ReleaseAll(synth);
                }
            }
        }

        if (_clickEnv < 1e-5)
        {
            return 0;
        }

        _clickPhase += _clickFreq / _sampleRate;
        if (_clickPhase >= 1)
        {
            _clickPhase -= 1;
        }

        var v = Math.Sin(_clickPhase * Math.Tau) * _clickEnv;
        _clickEnv *= _clickDecay;
        return (float)v;
    }

    private void Fire(double from, double to, PolySynth synth)
    {
        var ev = _sequence.Events;
        while (_cursor < ev.Length && ev[_cursor].Beat < to)
        {
            var e = ev[_cursor++];
            if (e.Beat < from)
            {
                continue; // vor der aktuellen Position (z. B. nach Seek mitten in eine Note)
            }

            if (e.On)
            {
                synth.NoteOn(e.Note, e.Velocity);
                _sounding[e.Note] = true;
            }
            else if (_sounding[e.Note])
            {
                synth.NoteOff(e.Note);
                _sounding[e.Note] = false;
            }
        }
    }

    /// <summary>Klick, wenn im Intervall (from, to] ein ganzer Beat liegt – bzw. genau auf from beim Start/Loop-Sprung.</summary>
    private void Click(double from, double to, bool atStart)
    {
        if (!MetronomeEnabled)
        {
            return;
        }

        var beat = Math.Floor(to); // pro Frame liegt höchstens ein ganzer Beat im Intervall
        if (beat > from || (atStart && beat == from))
        {
            var downbeat = BeatsPerBar > 0 && ((long)beat % BeatsPerBar) == 0;
            _clickFreq = downbeat ? 1760 : 1320;
            _clickPhase = 0;
            _clickEnv = Math.Clamp(MetronomeVolume, 0, 1);
        }
    }

    private void ReleaseAll(PolySynth synth)
    {
        for (var n = 0; n < 128; n++)
        {
            if (_sounding[n])
            {
                synth.NoteOff(n);
                _sounding[n] = false;
            }
        }
    }
}
