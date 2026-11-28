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
}

public enum EngineCommandType : byte
{
    SetParam,
    ResetPhase,
}

/// <summary>Command von UI/MIDI an den Audio-Thread. Unmanaged struct, damit die Queue nicht allokiert.</summary>
public readonly record struct EngineCommand(EngineCommandType Type, EngineParam Param, double Value)
{
    public static EngineCommand Set(EngineParam param, double value) => new(EngineCommandType.SetParam, param, value);

    public static EngineCommand Set(EngineParam param, bool value) => new(EngineCommandType.SetParam, param, value ? 1 : 0);

    public static EngineCommand ResetPhase() => new(EngineCommandType.ResetPhase, default, 0);
}

/// <summary>Ein Stereo-Sample für den Scope (X = links, Y = rechts).</summary>
public readonly record struct ScopeSample(float X, float Y);
