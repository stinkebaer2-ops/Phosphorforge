using PhosphorForge.Core.Effects;
using PhosphorForge.Core.Modulation;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Timeline;

namespace PhosphorForge.Core.Project;

/// <summary>
/// Vollständiger Zustand eines Projekts – alles, was Bild und Klang bestimmt. Reines Datenobjekt:
/// wird als <c>project.json</c> in der .pfproj-Datei gespeichert, für Undo-Schnappschüsse benutzt
/// und (ohne Noten) als Inhalt von Szenen-Presets. Reine Bedien-Zustände (Auswahl, Oktave der
/// PC-Tastatur, Audiogerät, Darstellungsqualität) gehören nicht hierher.
/// </summary>
public sealed class ProjectDocument
{
    /// <summary>Aktuelle Formatversion. Ältere Dateien werden beim Laden migriert.</summary>
    public const int CurrentFormatVersion = 1;

    public int FormatVersion { get; set; } = CurrentFormatVersion;

    /// <summary>Programmversion, mit der gespeichert wurde (nur zur Information).</summary>
    public string AppVersion { get; set; } = AppInfo.Version;

    public string Name { get; set; } = "Unbenannt";

    public Scene Scene { get; set; } = new() { Name = "Szene 1" };

    public SignalSettings Signal { get; set; } = new();

    public SynthSettings Synth { get; set; } = new();

    public ModulationSettings Modulation { get; set; } = new();

    public List<EffectDefinition> MasterEffects { get; set; } = [];

    public LookSettings Look { get; set; } = new();

    public TimelineModel Timeline { get; set; } = new();

    /// <summary>Importierte Audiodatei (null = keine). Die Datei selbst steht in <see cref="AudioData"/>.</summary>
    public AudioTrackSettings? AudioTrack { get; set; }

    /// <summary>
    /// Inhalt der Audiodatei (Originalbytes). Nicht im JSON: liegt in der .pfproj als eigener Eintrag und
    /// fehlt in Undo-Schnappschüssen (die Datei ändert sich dort nicht).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public byte[]? AudioData { get; set; }
}

/// <summary>Einstellungen der Audiodatei-Spur (läuft synchron zum Transport).</summary>
public sealed class AudioTrackSettings
{
    /// <summary>Dateiname (mit Endung, bestimmt das Format beim Dekodieren).</summary>
    public string FileName { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    /// <summary>Lautstärke 0..2.</summary>
    public double Gain { get; set; } = 1;

    /// <summary>true = Signal ersetzen (nur die Datei anschauen), false = zum Signal mischen.</summary>
    public bool Replace { get; set; } = true;

    /// <summary>Versatz in Sekunden: positiv = Datei beginnt später.</summary>
    public double OffsetSeconds { get; set; }
}

/// <summary>Grundsignal: Dauerton, Größe, Lautstärke und Ausgangsstufe.</summary>
public sealed class SignalSettings
{
    public double Frequency { get; set; } = 110;

    public double ShapeSize { get; set; } = 0.8;

    public double Volume { get; set; } = 0.5;

    public int Oversampling { get; set; } = 2;

    public bool SwapXY { get; set; }

    public bool InvertX { get; set; }

    public bool InvertY { get; set; }

    public bool DcBlocker { get; set; } = true;

    public bool Limiter { get; set; } = true;
}

/// <summary>Synth-Einstellungen (Stimmen, Hüllkurve, Glide, Unisono).</summary>
public sealed class SynthSettings
{
    public bool Drone { get; set; } = true;

    public int VoiceLimit { get; set; } = 8;

    public bool TimeSlice { get; set; }

    public double SliceMs { get; set; } = 2;

    public double AttackMs { get; set; } = 5;

    public double DecayMs { get; set; } = 200;

    public double Sustain { get; set; } = 0.8;

    public double ReleaseMs { get; set; } = 300;

    public double GlideMs { get; set; }

    public bool GlideLegato { get; set; }

    public int Unison { get; set; } = 1;

    public double UnisonDetune { get; set; } = 12;

    public double VelocitySensitivity { get; set; } = 0.5;

    public double PitchBendRange { get; set; } = 2;
}

/// <summary>LFOs, Makros, Modulationsmatrix und MIDI-Zuordnungen.</summary>
public sealed class ModulationSettings
{
    public List<LfoSettings> Lfos { get; set; } = [];

    public List<MacroSettings> Macros { get; set; } = [];

    public List<RouteSettings> Routes { get; set; } = [];

    public List<MidiMappingSettings> MidiMappings { get; set; } = [];
}

public sealed class LfoSettings
{
    public LfoShape Shape { get; set; }

    public double Rate { get; set; } = 1;

    public double Phase { get; set; }

    public bool Bipolar { get; set; } = true;
}

public sealed class MacroSettings
{
    public string Name { get; set; } = string.Empty;

    public double Value { get; set; }
}

/// <summary>Eine Route: Quelle → Engine-Ziel oder Shape-Parameter (<see cref="ShapeId"/> + <see cref="Key"/>).</summary>
public sealed class RouteSettings
{
    public ModSource Source { get; set; }

    public EngineModTarget? Engine { get; set; }

    public Guid ShapeId { get; set; }

    public string? Key { get; set; }

    public double Amount { get; set; }
}

/// <summary>
/// MIDI-CC-Zuordnung. <see cref="Target"/> benennt das Objekt („audio“, „synth“, „scope“, „timeline“,
/// „lfo:1“, „macro:3“, „route:0“, „shape:{id}:{key}“, „effect:{id}:{key}“), <see cref="Property"/> die Eigenschaft.
/// </summary>
public sealed class MidiMappingSettings
{
    public int Controller { get; set; }

    public string Target { get; set; } = string.Empty;

    public string Property { get; set; } = string.Empty;

    public double Min { get; set; }

    public double Max { get; set; } = 1;

    public string Name { get; set; } = string.Empty;
}

/// <summary>Look des Scopes (Farbe, Strahl, Nachleuchten, CRT). Qualitätsstufen sind Programmeinstellungen.</summary>
public sealed class LookSettings
{
    /// <summary>Id des Looks („p31“, „amber“ … oder „custom“).</summary>
    public string LookId { get; set; } = "p31";

    public string CustomColor { get; set; } = "#FF8C3C";

    public bool UsePhosphor { get; set; } = true;

    public double Intensity { get; set; } = 1.0;

    public double BeamWidth { get; set; } = 2.2;

    public double Glow { get; set; } = 0.8;

    public double PersistenceMs { get; set; } = 60;

    public double Zoom { get; set; } = 1.0;

    public bool ShowGrid { get; set; } = true;

    public bool Crt { get; set; }

    public double Curvature { get; set; } = 0.35;

    public double Noise { get; set; } = 0.25;
}
