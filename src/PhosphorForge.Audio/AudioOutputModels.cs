using PhosphorForge.Core.Localization;

namespace PhosphorForge.Audio;

/// <summary>Ein Ausgabegerät.</summary>
public sealed record AudioDeviceInfo(string Id, string Name, bool IsDefault)
{
    public override string ToString() => IsDefault ? L.F("{0} (Standard)", Name) : Name;
}

/// <summary>Gewünschte Ausgabe-Einstellungen. <see cref="DeviceId"/> = null bedeutet Standardgerät (folgt Wechseln).</summary>
public sealed record AudioOutputSettings(string? DeviceId, bool Exclusive, int SampleRate, int BufferSize)
{
    public static AudioOutputSettings Default { get; } = new(null, false, AudioFormat.Default.SampleRate, AudioFormat.Default.BufferSize);
}

/// <summary>Zustand der Ausgabe für die Anzeige.</summary>
public sealed record AudioOutputStatus(bool IsRunning, string? DeviceName, int SampleRate, double LatencyMs, bool Exclusive, string? Error)
{
    public static AudioOutputStatus Stopped { get; } = new(false, null, 0, 0, false, null);
}

/// <summary>Audio-Ausgabe (WASAPI, später ASIO). Alle Methoden sind von beliebigen Threads aufrufbar.</summary>
public interface IAudioOutputService : IDisposable
{
    AudioOutputStatus Status { get; }

    /// <summary>Wird bei jeder Zustandsänderung ausgelöst (nicht auf dem UI-Thread!).</summary>
    event EventHandler<AudioOutputStatus>? StatusChanged;

    /// <summary>Wird ausgelöst, wenn Geräte hinzukommen/verschwinden (nicht auf dem UI-Thread!).</summary>
    event EventHandler? DevicesChanged;

    IReadOnlyList<AudioDeviceInfo> GetOutputDevices();

    /// <summary>Startet (oder startet neu) mit den Einstellungen. Wirft nicht; Fehler landen in <see cref="Status"/>.</summary>
    void Start(AudioOutputSettings settings);

    void Stop();
}
