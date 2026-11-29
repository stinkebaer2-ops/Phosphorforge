namespace PhosphorForge.Core.Engine;

/// <summary>Parameter der Engine, die per Command aus UI/MIDI gesetzt werden.</summary>
public enum EngineParam : byte
{
    /// <summary>Wiederholfrequenz des Bildes in Hz (= Tonhöhe).</summary>
    Frequency,

    /// <summary>Bildgröße 0..1 (= Lautstärke vor dem Master).</summary>
    ShapeSize,

    /// <summary>Master-Lautstärke 0..1.</summary>
    MasterVolume,

    /// <summary>X und Y vertauschen (0/1).</summary>
    SwapXY,

    /// <summary>X invertieren (0/1).</summary>
    InvertX,

    /// <summary>Y invertieren (0/1).</summary>
    InvertY,

    /// <summary>DC-Blocker aktiv (0/1).</summary>
    DcBlocker,

    /// <summary>Soft-Clip/Limiter aktiv (0/1).</summary>
    Limiter,

    /// <summary>Mono-Check: beide Kanäle als (L+R)/2 ausgeben (0/1).</summary>
    MonoCheck,

    /// <summary>Ton an/aus (0/1), mit Ein-/Ausblenden.</summary>
    Gate,

    /// <summary>Oversampling-Faktor der internen Erzeugung (1, 2 oder 4).</summary>
    Oversampling,

    /// <summary>Überblendzeit beim Szenenwechsel in Millisekunden (0 = harter Wechsel).</summary>
    SceneCrossfadeMs,

    /// <summary>Dauerton mit der Frequenz <see cref="Frequency"/> an/aus (0/1), unabhängig von Noten.</summary>
    Drone,

    /// <summary>Maximale Stimmenzahl 1..8 (1 = Mono mit Legato).</summary>
    VoiceLimit,

    /// <summary>Stimmen mischen: 0 = Summe, 1 = Zeitscheiben.</summary>
    VoiceMix,

    /// <summary>Länge einer Zeitscheibe in Millisekunden.</summary>
    SliceMs,

    /// <summary>Hüllkurve: Attack in Sekunden.</summary>
    Attack,

    /// <summary>Hüllkurve: Decay in Sekunden.</summary>
    Decay,

    /// <summary>Hüllkurve: Sustain-Pegel 0..1.</summary>
    Sustain,

    /// <summary>Hüllkurve: Release in Sekunden.</summary>
    Release,

    /// <summary>Glide-Zeit in Sekunden (0 = aus).</summary>
    Glide,

    /// <summary>Glide nur bei gebundenem Spiel (0/1).</summary>
    GlideLegato,

    /// <summary>Unisono-Kopien pro Stimme 1..4.</summary>
    Unison,

    /// <summary>Verstimmung der Unisono-Kopien in Cent.</summary>
    UnisonDetune,

    /// <summary>Anschlagdynamik 0..1.</summary>
    VelocitySensitivity,

    /// <summary>Pitch-Bend-Bereich in Halbtönen.</summary>
    PitchBendRange,

    /// <summary>Haltepedal (0/1).</summary>
    SustainPedal,

    /// <summary>Makro setzen: <c>Note</c> = Index 0..7, Wert 0..1.</summary>
    Macro,

    /// <summary>Modulationsrad 0..1.</summary>
    ModWheel,

    /// <summary>LFO-Tempo in Hz: <c>Note</c> = LFO-Index 0..3.</summary>
    LfoRate,

    /// <summary>LFO-Wellenform (<see cref="Modulation.LfoShape"/>): <c>Note</c> = LFO-Index.</summary>
    LfoShape,

    /// <summary>LFO-Phasenversatz 0..1: <c>Note</c> = LFO-Index.</summary>
    LfoPhase,

    /// <summary>LFO bipolar (0/1): <c>Note</c> = LFO-Index.</summary>
    LfoBipolar,

    /// <summary>Tempo in BPM.</summary>
    Bpm,

    /// <summary>Schläge pro Takt.</summary>
    BeatsPerBar,

    /// <summary>Loop an/aus (0/1).</summary>
    LoopEnabled,

    /// <summary>Loop-Anfang in Beats.</summary>
    LoopStart,

    /// <summary>Loop-Ende in Beats.</summary>
    LoopEnd,

    /// <summary>Ende des Stücks in Beats (ohne Loop wird dort angehalten).</summary>
    SongEnd,

    /// <summary>Metronom an/aus (0/1).</summary>
    Metronome,

    /// <summary>Metronom-Lautstärke 0..1.</summary>
    MetronomeVolume,

    /// <summary>Audiodatei-Spur an/aus (0/1).</summary>
    TrackEnabled,

    /// <summary>Lautstärke der Audiodatei 0..2.</summary>
    TrackGain,

    /// <summary>0 = zum Signal mischen, 1 = Signal ersetzen (nur die Datei).</summary>
    TrackReplace,

    /// <summary>Versatz der Datei in Sekunden (positiv = Datei startet später im Stück).</summary>
    TrackOffset,
}

public enum EngineCommandType : byte
{
    SetParam,
    ResetPhase,

    /// <summary>Note an: <c>Note</c> = MIDI-Note, <c>Value</c> = Anschlag 0..1.</summary>
    NoteOn,

    /// <summary>Note aus: <c>Note</c> = MIDI-Note.</summary>
    NoteOff,

    /// <summary>Alle Noten loslassen (<c>Value</c> ≥ 0,5 = sofort stumm).</summary>
    AllNotesOff,

    /// <summary>Pitch-Bend: <c>Value</c> = −1..1.</summary>
    PitchBend,

    /// <summary>Alle LFOs auf Phase 0 setzen.</summary>
    ResetLfos,

    /// <summary>Transport starten.</summary>
    TransportPlay,

    /// <summary>Transport anhalten (Position bleibt).</summary>
    TransportPause,

    /// <summary>Position setzen: <c>Value</c> = Beat.</summary>
    TransportSeek,
}

/// <summary>Command von UI/MIDI an den Audio-Thread. Unmanaged struct, damit die Queue nicht allokiert.</summary>
public readonly record struct EngineCommand(EngineCommandType Type, EngineParam Param, double Value, int Note = 0)
{
    public static EngineCommand NoteOn(int note, double velocity) => new(EngineCommandType.NoteOn, default, velocity, note);

    public static EngineCommand NoteOff(int note) => new(EngineCommandType.NoteOff, default, 0, note);

    public static EngineCommand AllNotesOff(bool hard = false) => new(EngineCommandType.AllNotesOff, default, hard ? 1 : 0);

    public static EngineCommand PitchBend(double amount) => new(EngineCommandType.PitchBend, default, amount);

    public static EngineCommand Set(EngineParam param, double value) => new(EngineCommandType.SetParam, param, value);

    public static EngineCommand Set(EngineParam param, bool value) => new(EngineCommandType.SetParam, param, value ? 1 : 0);

    public static EngineCommand ResetPhase() => new(EngineCommandType.ResetPhase, default, 0);

    /// <summary>Parameter mit Index (Makro-Nummer, LFO-Nummer).</summary>
    public static EngineCommand SetIndexed(EngineParam param, int index, double value) => new(EngineCommandType.SetParam, param, value, index);
}

/// <summary>Ein Stereo-Sample für den Scope (X = links, Y = rechts).</summary>
public readonly record struct ScopeSample(float X, float Y);
