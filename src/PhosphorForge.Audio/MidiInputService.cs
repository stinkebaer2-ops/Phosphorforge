using NAudio;
using NAudio.Midi;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Infrastructure;
using PhosphorForge.Core.Synth;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Audio;

/// <summary>Ein MIDI-Eingang.</summary>
public sealed record MidiDeviceInfo(int Index, string Name);

/// <summary>MIDI-Eingang: Noten, Pitch-Bend, Haltepedal → Engine; Ereignisse für die UI.</summary>
public interface IMidiInputService : IDisposable
{
    /// <summary>Wird im MIDI-Thread ausgelöst. Empfänger müssen selbst in den UI-Thread wechseln.</summary>
    event EventHandler<MidiInputEvent>? MessageReceived;

    /// <summary>Name des geöffneten Geräts oder null.</summary>
    string? OpenDeviceName { get; }

    /// <summary>0 = alle Kanäle, 1..16 = nur dieser.</summary>
    int ChannelFilter { get; set; }

    IReadOnlyList<MidiDeviceInfo> GetDevices();

    /// <summary>Öffnet ein Gerät nach Name (Indizes ändern sich beim Ein-/Ausstecken). Fehlertext oder null.</summary>
    string? Open(string name);

    void Close();
}

/// <summary>
/// MIDI über die Windows-Multimedia-API (NAudio.Midi). Nachrichten gehen ohne Umweg über die
/// lock-freie Command-Queue direkt an den Audio-Thread (geringste Latenz).
/// </summary>
public sealed class MidiInputService(SignalEngine engine, ILog log) : IMidiInputService
{
    private readonly object _gate = new();
    private MidiIn? _input;

    public event EventHandler<MidiInputEvent>? MessageReceived;

    public string? OpenDeviceName { get; private set; }

    public int ChannelFilter { get; set; }

    public IReadOnlyList<MidiDeviceInfo> GetDevices()
    {
        var list = new List<MidiDeviceInfo>();
        try
        {
            for (var i = 0; i < MidiIn.NumberOfDevices; i++)
            {
                list.Add(new MidiDeviceInfo(i, MidiIn.DeviceInfo(i).ProductName));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MmException or PlatformNotSupportedException)
        {
            // Kein MIDI-Subsystem (z. B. Nicht-Windows): einfach keine Geräte.
            log.Warn("MIDI-Geräte konnten nicht gelesen werden: {Message}", ex.Message);
        }

        return list;
    }

    public string? Open(string name)
    {
        lock (_gate)
        {
            CloseCore();
            var device = GetDevices().FirstOrDefault(d => d.Name == name);
            if (device is null)
            {
                return L.F("MIDI-Gerät „{0}“ nicht gefunden.", name);
            }

            try
            {
                var input = new MidiIn(device.Index);
                input.MessageReceived += OnMessage;
                input.Start();
                _input = input;
                OpenDeviceName = name;
                log.Info("MIDI-Eingang geöffnet: {Device}", name);
                return null;
            }
            catch (Exception ex) when (ex is MmException or DllNotFoundException or InvalidOperationException)
            {
                log.Warn("MIDI-Gerät {Device} konnte nicht geöffnet werden: {Message}", name, ex.Message);
                return L.F("MIDI-Gerät konnte nicht geöffnet werden ({0}). Wird es von einem anderen Programm benutzt?", ex.Message);
            }
        }
    }

    public void Close()
    {
        lock (_gate)
        {
            CloseCore();
        }
    }

    public void Dispose() => Close();

    private void CloseCore()
    {
        if (_input is null)
        {
            return;
        }

        try
        {
            _input.MessageReceived -= OnMessage;
            _input.Stop();
            _input.Dispose();
        }
        catch (MmException ex)
        {
            log.Warn("MIDI-Gerät konnte nicht sauber geschlossen werden: {Message}", ex.Message);
        }

        _input = null;
        OpenDeviceName = null;
        engine.Commands.TryEnqueue(EngineCommand.AllNotesOff()); // keine hängenden Töne
    }

    private void OnMessage(object? sender, MidiInMessageEventArgs e)
    {
        if (MidiRouter.TryTranslate(e.RawMessage, ChannelFilter, out var cmd, out var evt))
        {
            engine.Commands.TryEnqueue(cmd);
        }

        if (evt.Kind != MidiEventKind.None)
        {
            MessageReceived?.Invoke(this, evt);
        }
    }
}
