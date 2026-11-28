namespace PhosphorForge.Core.Synth;

/// <summary>Wie mehrere gleichzeitige Stimmen zu einem XY-Signal werden.</summary>
public enum VoiceMixMode
{
    /// <summary>Signale addieren (klingt wie ein echter Akkord; das Bild überlagert sich).</summary>
    Sum = 0,

    /// <summary>Zeitscheiben: abwechselnd je eine Stimme zeichnen (jede Form bleibt erkennbar, leichtes Schnarren).</summary>
    TimeSlice = 1,
}

/// <summary>ADSR-Hüllkurve einer Stimme. Attack linear, Decay/Release exponentiell (natürlicher Klang).</summary>
public struct AdsrEnvelope
{
    public enum Stage : byte
    {
        Idle,
        Attack,
        Decay,
        Sustain,
        Release,
    }

    private const double Silence = 1e-4;

    public Stage Current;
    public double Level;

    public readonly bool IsActive => Current != Stage.Idle;

    public void Trigger() => Current = Stage.Attack; // ab aktuellem Pegel: kein Klick bei Neuanschlag

    public void Release()
    {
        if (Current != Stage.Idle)
        {
            Current = Stage.Release;
        }
    }

    public void Kill()
    {
        Current = Stage.Idle;
        Level = 0;
    }

    public double Next(in AdsrCoefficients c)
    {
        switch (Current)
        {
            case Stage.Attack:
                Level += c.AttackStep;
                if (Level >= 1)
                {
                    Level = 1;
                    Current = Stage.Decay;
                }

                break;
            case Stage.Decay:
                Level = c.Sustain + ((Level - c.Sustain) * c.DecayCoef);
                if (Math.Abs(Level - c.Sustain) < Silence)
                {
                    Level = c.Sustain;
                    Current = Stage.Sustain;
                }

                break;
            case Stage.Sustain:
                // Sustain kann sich live ändern → sanft nachführen.
                Level = c.Sustain + ((Level - c.Sustain) * c.DecayCoef);
                break;
            case Stage.Release:
                Level *= c.ReleaseCoef;
                if (Level < Silence)
                {
                    Kill();
                }

                break;
        }

        return Level;
    }
}

/// <summary>Vorberechnete Faktoren für eine Abtastrate (ändern sich nur bei Reglerbewegung).</summary>
public struct AdsrCoefficients
{
    public double AttackStep;
    public double DecayCoef;
    public double Sustain;
    public double ReleaseCoef;

    /// <summary>Zeiten in Sekunden; Decay/Release = Zeit bis auf 1 % (≈ 4,6 Zeitkonstanten).</summary>
    public static AdsrCoefficients Create(double attack, double decay, double sustain, double release, double sampleRate)
    {
        var dt = 1.0 / sampleRate;
        return new AdsrCoefficients
        {
            AttackStep = attack <= dt ? 1.0 : dt / attack,
            DecayCoef = decay <= dt ? 0.0 : Math.Exp(-dt * 4.6 / decay),
            Sustain = Math.Clamp(sustain, 0, 1),
            ReleaseCoef = release <= dt ? 0.0 : Math.Exp(-dt * 4.6 / release),
        };
    }
}

/// <summary>Eine Synth-Stimme. Wird nur vom Audio-Thread angefasst.</summary>
public sealed class SynthVoice
{
    public const int MaxUnison = 4;

    public int Note = -1;
    public double Pitch;        // aktuelle Tonhöhe (Halbtöne, gleitet)
    public double TargetPitch;
    public double Velocity;
    public bool Held;           // Taste gedrückt
    public bool Sustained;      // Taste los, aber Haltepedal unten
    public long Order;          // Anschlag-Reihenfolge (für Stimmenklau)
    public AdsrEnvelope Envelope;
    public readonly double[] Phases = new double[MaxUnison];
    public readonly double[] Frequencies = new double[MaxUnison];
    public double Amplitude;    // Hüllkurve × Anschlag, für den Mischer

    public bool IsActive => Envelope.IsActive;
}

/// <summary>
/// Stimmenverwaltung des Synths: bis zu 8 Stimmen, ADSR, Glide, Unisono, Haltepedal, Pitch-Bend,
/// Mono-Modus mit Legato und Notenstapel (letzte Note gewinnt). Rein Audio-Thread, allokationsfrei.
/// Die eigentliche Klangerzeugung (Szene abtasten) übernimmt die Engine.
/// </summary>
public sealed class PolySynth
{
    public const int MaxVoices = 8;
    private const int NoteStackSize = 32;

    private readonly SynthVoice[] _voices;
    private readonly int[] _noteStack = new int[NoteStackSize];
    private int _noteStackCount;
    private long _order;
    private double _lastPitch = 60;
    private double _sampleRate = 48000;
    private AdsrCoefficients _adsr;
    private double _glideCoef;

    private double _attack = 0.005;
    private double _decay = 0.2;
    private double _sustain = 0.8;
    private double _release = 0.3;
    private double _glide;
    private int _unison = 1;
    private double _detuneCents = 12;
    private bool _sustainPedal;

    public PolySynth()
    {
        _voices = new SynthVoice[MaxVoices];
        for (var i = 0; i < MaxVoices; i++)
        {
            _voices[i] = new SynthVoice();
        }

        Prepare(48000);
    }

    public IReadOnlyList<SynthVoice> Voices => _voices;

    /// <summary>Wie viele Stimmen gleichzeitig klingen dürfen (1 = Mono mit Legato).</summary>
    public int VoiceLimit { get; private set; } = MaxVoices;

    public VoiceMixMode MixMode { get; set; } = VoiceMixMode.Sum;

    /// <summary>Glide nur, wenn beim Anschlag schon eine Taste gehalten wird.</summary>
    public bool LegatoGlideOnly { get; set; }

    /// <summary>0 = Anschlag egal, 1 = Lautstärke folgt voll dem Anschlag.</summary>
    public double VelocitySensitivity { get; set; } = 0.5;

    /// <summary>Pitch-Bend in Halbtönen (bereits mit dem Bereich multipliziert).</summary>
    public double PitchBend { get; private set; }

    public double PitchBendRange { get; set; } = 2;

    /// <summary>Zusätzliche Tonhöhe aus der Modulation (Halbtöne), wirkt wie Pitch-Bend.</summary>
    public double ModPitch { get; set; }

    public int Unison => _unison;

    public double UnisonDetuneCents => _detuneCents;

    public int ActiveVoiceCount
    {
        get
        {
            var n = 0;
            foreach (var v in _voices)
            {
                if (v.IsActive)
                {
                    n++;
                }
            }

            return n;
        }
    }

    public void Prepare(double sampleRate)
    {
        _sampleRate = sampleRate;
        UpdateCoefficients();
        AllNotesOff(hard: true);
    }

    public void SetAdsr(double? attack = null, double? decay = null, double? sustain = null, double? release = null)
    {
        _attack = Math.Clamp(attack ?? _attack, 0, 10);
        _decay = Math.Clamp(decay ?? _decay, 0, 10);
        _sustain = Math.Clamp(sustain ?? _sustain, 0, 1);
        _release = Math.Clamp(release ?? _release, 0, 20);
        UpdateCoefficients();
    }

    /// <summary>Glide-Zeit in Sekunden (0 = aus).</summary>
    public void SetGlide(double seconds)
    {
        _glide = Math.Clamp(seconds, 0, 5);
        UpdateCoefficients();
    }

    public void SetUnison(int voices, double detuneCents)
    {
        _unison = Math.Clamp(voices, 1, SynthVoice.MaxUnison);
        _detuneCents = Math.Clamp(detuneCents, 0, 100);
    }

    public void SetVoiceLimit(int limit)
    {
        VoiceLimit = Math.Clamp(limit, 1, MaxVoices);
        for (var i = VoiceLimit; i < MaxVoices; i++)
        {
            _voices[i].Envelope.Release();
            _voices[i].Held = false;
            _voices[i].Sustained = false;
        }
    }

    /// <summary>Pitch-Bend −1..1.</summary>
    public void SetPitchBend(double amount) => PitchBend = Math.Clamp(amount, -1, 1) * PitchBendRange;

    public void SetSustainPedal(bool down)
    {
        _sustainPedal = down;
        if (!down)
        {
            foreach (var v in _voices)
            {
                if (v.Sustained)
                {
                    v.Sustained = false;
                    if (!v.Held)
                    {
                        v.Envelope.Release();
                    }
                }
            }
        }
    }

    public void NoteOn(int note, double velocity)
    {
        if ((uint)note > 127)
        {
            return;
        }

        if (velocity <= 0)
        {
            NoteOff(note);
            return;
        }

        velocity = Math.Min(velocity, 1);
        var anyHeld = PushNote(note);

        if (VoiceLimit == 1)
        {
            var v = _voices[0];
            var legato = v.IsActive && (anyHeld || v.Sustained) && v.Envelope.Current != AdsrEnvelope.Stage.Release;
            v.Note = note;
            v.TargetPitch = note;
            v.Held = true;
            v.Sustained = false;
            if (!legato)
            {
                StartVoice(v, note, velocity, anyHeld);
            }
            else if (_glide <= 0)
            {
                v.Pitch = note;
            }

            _lastPitch = note;
            return;
        }

        var voice = FindVoiceFor(note);
        voice.Note = note;
        voice.TargetPitch = note;
        voice.Held = true;
        voice.Sustained = false;
        StartVoice(voice, note, velocity, anyHeld);
        _lastPitch = note;
    }

    public void NoteOff(int note)
    {
        if ((uint)note > 127)
        {
            return;
        }

        RemoveNote(note);
        if (VoiceLimit == 1)
        {
            var v = _voices[0];
            if (v.Note != note || !v.Held)
            {
                return;
            }

            if (_noteStackCount > 0)
            {
                // Zur vorher gehaltenen Note zurück (legato).
                var prev = _noteStack[_noteStackCount - 1];
                v.Note = prev;
                v.TargetPitch = prev;
                if (_glide <= 0)
                {
                    v.Pitch = prev;
                }

                return;
            }

            ReleaseVoice(v);
            return;
        }

        foreach (var v in _voices)
        {
            if (v.Held && v.Note == note)
            {
                ReleaseVoice(v);
            }
        }
    }

    public void AllNotesOff(bool hard = false)
    {
        _noteStackCount = 0;
        _sustainPedal = false;
        foreach (var v in _voices)
        {
            v.Held = false;
            v.Sustained = false;
            if (hard)
            {
                v.Envelope.Kill();
                v.Amplitude = 0;
                v.Note = -1;
            }
            else
            {
                v.Envelope.Release();
            }
        }
    }

    /// <summary>
    /// Einmal pro Ausgabe-Frame: Hüllkurven, Glide und Frequenzen der Unisono-Kopien aktualisieren.
    /// </summary>
    public void Tick()
    {
        var bend = PitchBend + ModPitch;
        var unison = _unison;
        for (var i = 0; i < MaxVoices; i++)
        {
            var v = _voices[i];
            if (!v.IsActive)
            {
                v.Amplitude = 0;
                continue;
            }

            var env = v.Envelope.Next(in _adsr);
            v.Amplitude = env * (1 - (VelocitySensitivity * (1 - v.Velocity)));
            if (_glideCoef > 0)
            {
                v.Pitch = v.TargetPitch + ((v.Pitch - v.TargetPitch) * _glideCoef);
            }
            else
            {
                v.Pitch = v.TargetPitch;
            }

            var basePitch = v.Pitch + bend;
            if (unison == 1)
            {
                v.Frequencies[0] = NoteToFrequency(basePitch);
            }
            else
            {
                for (var k = 0; k < unison; k++)
                {
                    // Symmetrisch um die Grundtonhöhe verteilt: −detune … +detune.
                    var spread = ((2.0 * k / (unison - 1)) - 1.0) * _detuneCents / 100.0;
                    v.Frequencies[k] = NoteToFrequency(basePitch + spread);
                }
            }
        }
    }

    /// <summary>Zuletzt angeschlagene klingende Stimme (für Modulationsquellen Anschlag/Hüllkurve/Tonhöhe).</summary>
    public bool TryGetLeadVoice(out double velocity, out double envelope, out double pitch)
    {
        SynthVoice? lead = null;
        foreach (var v in _voices)
        {
            if (v.IsActive && (lead is null || v.Order > lead.Order))
            {
                lead = v;
            }
        }

        if (lead is null)
        {
            velocity = 0;
            envelope = 0;
            pitch = 60;
            return false;
        }

        velocity = lead.Velocity;
        envelope = lead.Envelope.Level;
        pitch = lead.Pitch;
        return true;
    }

    public static double NoteToFrequency(double note) => 440.0 * Math.Pow(2.0, (note - 69.0) / 12.0);

    public static double FrequencyToNote(double frequency) => 69.0 + (12.0 * Math.Log2(Math.Max(frequency, 1e-6) / 440.0));

    private void StartVoice(SynthVoice v, int note, double velocity, bool anyHeld)
    {
        var glide = _glide > 0 && (!LegatoGlideOnly || anyHeld);
        if (!v.IsActive)
        {
            // Frisch gestartete Stimme: Phasen der Unisono-Kopien verteilen (breiteres Bild, weniger Auslöschung).
            for (var k = 0; k < SynthVoice.MaxUnison; k++)
            {
                v.Phases[k] = k * 0.25;
            }

            v.Pitch = glide ? _lastPitch : note;
        }
        else if (!glide)
        {
            v.Pitch = note;
        }

        v.Velocity = velocity;
        v.Order = ++_order;
        v.Envelope.Trigger();
    }

    private void ReleaseVoice(SynthVoice v)
    {
        v.Held = false;
        if (_sustainPedal)
        {
            v.Sustained = true;
        }
        else
        {
            v.Envelope.Release();
        }
    }

    private SynthVoice FindVoiceFor(int note)
    {
        // 1. Dieselbe Note klingt noch (z. B. im Release) → diese Stimme neu anschlagen.
        for (var i = 0; i < VoiceLimit; i++)
        {
            if (_voices[i].IsActive && _voices[i].Note == note)
            {
                return _voices[i];
            }
        }

        // 2. Freie Stimme.
        for (var i = 0; i < VoiceLimit; i++)
        {
            if (!_voices[i].IsActive)
            {
                return _voices[i];
            }
        }

        // 3. Stimmenklau: leiseste Stimme im Release, sonst die älteste.
        SynthVoice? best = null;
        for (var i = 0; i < VoiceLimit; i++)
        {
            var v = _voices[i];
            if (v.Envelope.Current == AdsrEnvelope.Stage.Release && (best is null || v.Envelope.Level < best.Envelope.Level))
            {
                best = v;
            }
        }

        if (best is not null)
        {
            return best;
        }

        best = _voices[0];
        for (var i = 1; i < VoiceLimit; i++)
        {
            if (_voices[i].Order < best.Order)
            {
                best = _voices[i];
            }
        }

        return best;
    }

    /// <summary>Note auf den Stapel legen; gibt zurück, ob vorher schon eine Taste gehalten wurde.</summary>
    private bool PushNote(int note)
    {
        RemoveNote(note);
        var anyHeld = _noteStackCount > 0;
        if (_noteStackCount == NoteStackSize)
        {
            Array.Copy(_noteStack, 1, _noteStack, 0, NoteStackSize - 1);
            _noteStackCount--;
        }

        _noteStack[_noteStackCount++] = note;
        return anyHeld;
    }

    private void RemoveNote(int note)
    {
        for (var i = 0; i < _noteStackCount; i++)
        {
            if (_noteStack[i] == note)
            {
                Array.Copy(_noteStack, i + 1, _noteStack, i, _noteStackCount - i - 1);
                _noteStackCount--;
                return;
            }
        }
    }

    private void UpdateCoefficients()
    {
        _adsr = AdsrCoefficients.Create(_attack, _decay, _sustain, _release, _sampleRate);
        _glideCoef = _glide <= 0 ? 0 : Math.Exp(-4.6 / (_glide * _sampleRate));
    }
}
