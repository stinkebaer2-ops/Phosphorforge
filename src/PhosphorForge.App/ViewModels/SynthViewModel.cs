using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.Audio;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Synth;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.ViewModels;

/// <summary>
/// Synth-Einstellungen und Noten-Eingabe (PC-Tastatur, Klick-Klaviatur, MIDI). Alle Quellen laufen
/// hier zusammen, damit die Klaviatur jede klingende Taste anzeigen kann.
/// </summary>
public sealed partial class SynthViewModel : ObservableObject, IDisposable
{
    private static readonly string NoMidiDevice = L.T("– kein MIDI-Gerät –");

    /// <summary>QWERTZ-Belegung: Taste → Halbtonabstand zur Grundnote der PC-Tastatur.</summary>
    private static readonly Dictionary<Key, int> KeyMap = new()
    {
        // Untere Reihe (Y = Grundton C), schwarze Tasten in der Reihe darüber.
        [Key.Y] = 0, [Key.S] = 1, [Key.X] = 2, [Key.D] = 3, [Key.C] = 4, [Key.V] = 5, [Key.G] = 6,
        [Key.B] = 7, [Key.H] = 8, [Key.N] = 9, [Key.J] = 10, [Key.M] = 11, [Key.OemComma] = 12,
        [Key.L] = 13, [Key.OemPeriod] = 14, [Key.OemMinus] = 16,

        // Obere Reihe (Q = eine Oktave höher), schwarze Tasten auf der Ziffernreihe.
        [Key.Q] = 12, [Key.D2] = 13, [Key.W] = 14, [Key.D3] = 15, [Key.E] = 16, [Key.R] = 17, [Key.D5] = 18,
        [Key.T] = 19, [Key.D6] = 20, [Key.Z] = 21, [Key.D7] = 22, [Key.U] = 23, [Key.I] = 24, [Key.D9] = 25,
        [Key.O] = 26, [Key.D0] = 27, [Key.P] = 28,
    };

    private readonly SignalEngine _engine;
    private readonly IMidiInputService _midi;
    private readonly AudioViewModel _audio;
    private readonly Dictionary<Key, int> _pcKeysDown = [];
    private readonly int[] _noteSources = new int[128]; // wie viele Quellen halten die Note gerade

    public SynthViewModel(SignalEngine engine, IMidiInputService midi, AudioViewModel audio)
    {
        _engine = engine;
        _midi = midi;
        _audio = audio;
        _midi.MessageReceived += OnMidiMessage;

        // Startwerte an die Engine übergeben.
        engine.SetImmediate(EngineParam.Drone, _drone);
        engine.SetImmediate(EngineParam.VoiceLimit, _voiceLimit);
        engine.SetImmediate(EngineParam.VoiceMix, _timeSlice);
        engine.SetImmediate(EngineParam.SliceMs, _sliceMs);
        engine.SetImmediate(EngineParam.Attack, _attackMs / 1000);
        engine.SetImmediate(EngineParam.Decay, _decayMs / 1000);
        engine.SetImmediate(EngineParam.Sustain, _sustain);
        engine.SetImmediate(EngineParam.Release, _releaseMs / 1000);
        engine.SetImmediate(EngineParam.Glide, _glideMs / 1000);
        engine.SetImmediate(EngineParam.GlideLegato, _glideLegato);
        engine.SetImmediate(EngineParam.Unison, _unison);
        engine.SetImmediate(EngineParam.UnisonDetune, _unisonDetune);
        engine.SetImmediate(EngineParam.VelocitySensitivity, _velocitySensitivity);
        engine.SetImmediate(EngineParam.PitchBendRange, _pitchBendRange);

        RefreshMidiDevices();
    }

    /// <summary>Note an/aus (Anzeige auf der Klaviatur). Wird im UI-Thread ausgelöst.</summary>
    public event EventHandler<(int Note, bool On)>? NoteDisplayChanged;

    public IReadOnlyList<int> VoiceLimits { get; } = [1, 2, 3, 4, 5, 6, 7, 8];

    public IReadOnlyList<int> UnisonOptions { get; } = [1, 2, 3, 4];

    public IReadOnlyList<string> MidiChannels { get; } =
        [L.T("Alle Kanäle"), .. Enumerable.Range(1, 16).Select(i => L.F("Kanal {0}", i))];

    public ObservableCollection<string> MidiDevices { get; } = [];

    [ObservableProperty]
    private bool _drone = true;

    [ObservableProperty]
    private int _voiceLimit = 8;

    [ObservableProperty]
    private bool _timeSlice;

    [ObservableProperty]
    private double _sliceMs = 2;

    [ObservableProperty]
    private double _attackMs = 5;

    [ObservableProperty]
    private double _decayMs = 200;

    [ObservableProperty]
    private double _sustain = 0.8;

    [ObservableProperty]
    private double _releaseMs = 300;

    [ObservableProperty]
    private double _glideMs;

    [ObservableProperty]
    private bool _glideLegato;

    [ObservableProperty]
    private int _unison = 1;

    [ObservableProperty]
    private double _unisonDetune = 12;

    [ObservableProperty]
    private double _velocitySensitivity = 0.5;

    [ObservableProperty]
    private double _pitchBendRange = 2;

    /// <summary>Oktave der PC-Tastatur: Taste „Y“ = C dieser Oktave (C4 = MIDI 60).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PcBaseNote), nameof(OctaveText))]
    private int _octave = 4;

    [ObservableProperty]
    private string _selectedMidiDevice = NoMidiDevice;

    [ObservableProperty]
    private int _midiChannelIndex;

    [ObservableProperty]
    private string _midiStatus = string.Empty;

    public int PcBaseNote => (Octave + 1) * 12;

    public string OctaveText => L.F("Oktave {0} (Y = C{1})", Octave, Octave);

    public string MonoText => VoiceLimit == 1 ? L.T("Mono (Legato)") : L.F("{0} Stimmen", VoiceLimit);

    // ---------- Noten-Eingabe ----------
    public void NoteOn(int note, double velocity)
    {
        if ((uint)note > 127)
        {
            return;
        }

        _audio.EnsureRunning();
        _engine.Commands.TryEnqueue(EngineCommand.NoteOn(note, velocity));
        if (_noteSources[note]++ == 0)
        {
            NoteDisplayChanged?.Invoke(this, (note, true));
        }
    }

    public void NoteOff(int note)
    {
        if ((uint)note > 127 || _noteSources[note] == 0)
        {
            return;
        }

        if (--_noteSources[note] == 0)
        {
            _engine.Commands.TryEnqueue(EngineCommand.NoteOff(note));
            NoteDisplayChanged?.Invoke(this, (note, false));
        }
    }

    /// <summary>Alle Noten aus (z. B. Fenster verliert den Fokus → keine hängenden Töne).</summary>
    [RelayCommand]
    public void Panic()
    {
        _pcKeysDown.Clear();
        _engine.Commands.TryEnqueue(EngineCommand.AllNotesOff());
        for (var n = 0; n < 128; n++)
        {
            if (_noteSources[n] > 0)
            {
                _noteSources[n] = 0;
                NoteDisplayChanged?.Invoke(this, (n, false));
            }
        }
    }

    /// <summary>PC-Taste gedrückt. Gibt true zurück, wenn die Taste eine Note war (dann gilt sie als behandelt).</summary>
    public bool HandleKeyDown(Key key, bool isRepeat)
    {
        if (key == Key.PageUp || key == Key.PageDown)
        {
            if (!isRepeat)
            {
                Octave = Math.Clamp(Octave + (key == Key.PageUp ? 1 : -1), 0, 8);
            }

            return true;
        }

        if (!KeyMap.TryGetValue(key, out var offset))
        {
            return false;
        }

        if (!isRepeat && !_pcKeysDown.ContainsKey(key))
        {
            var note = PcBaseNote + offset;
            if (note <= 127)
            {
                _pcKeysDown[key] = note; // Note merken: Oktavwechsel bei gehaltener Taste löst trotzdem richtig
                NoteOn(note, 0.8);
            }
        }

        return true;
    }

    public bool HandleKeyUp(Key key)
    {
        if (_pcKeysDown.Remove(key, out var note))
        {
            NoteOff(note);
            return true;
        }

        return KeyMap.ContainsKey(key);
    }

    [RelayCommand]
    private void OctaveUp() => Octave = Math.Min(8, Octave + 1);

    [RelayCommand]
    private void OctaveDown() => Octave = Math.Max(0, Octave - 1);

    // ---------- MIDI ----------
    [RelayCommand]
    private void RefreshMidiDevices()
    {
        var keep = SelectedMidiDevice;
        MidiDevices.Clear();
        MidiDevices.Add(NoMidiDevice);
        foreach (var d in _midi.GetDevices())
        {
            MidiDevices.Add(d.Name);
        }

        if (!MidiDevices.Contains(keep))
        {
            keep = NoMidiDevice;
        }

        MidiStatus = MidiDevices.Count == 1 ? L.T("Kein MIDI-Eingang gefunden.") : L.F("{0} MIDI-Eingang/-Eingänge gefunden.", MidiDevices.Count - 1);

        // Erneut öffnen, auch wenn die Auswahl gleich bleibt: nach dem Einstecken kann der Index anders sein.
        if (keep == SelectedMidiDevice)
        {
            OnSelectedMidiDeviceChanged(keep);
        }
        else
        {
            SelectedMidiDevice = keep;
        }
    }

    partial void OnSelectedMidiDeviceChanged(string value)
    {
        if (string.IsNullOrEmpty(value) || value == NoMidiDevice)
        {
            _midi.Close();
            return;
        }

        var error = _midi.Open(value);
        MidiStatus = error ?? L.F("Verbunden: {0}", value);
    }

    partial void OnMidiChannelIndexChanged(int value) => _midi.ChannelFilter = Math.Clamp(value, 0, 16);

    private void OnMidiMessage(object? sender, MidiInputEvent e)
    {
        // MIDI-Thread: Ton ist schon unterwegs (direkt an die Engine). Hier nur die Anzeige.
        if (e.Kind is MidiEventKind.NoteOn or MidiEventKind.NoteOff or MidiEventKind.AllNotesOff)
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (e.Kind == MidiEventKind.AllNotesOff)
                {
                    Panic();
                }
                else
                {
                    if (e.Kind == MidiEventKind.NoteOn)
                    {
                        _audio.EnsureRunning();
                    }

                    NoteDisplayChanged?.Invoke(this, (e.Data1, e.Kind == MidiEventKind.NoteOn));
                }
            });
        }
    }

    public void Dispose()
    {
        _midi.MessageReceived -= OnMidiMessage;
        _midi.Dispose();
    }

    // ---------- Parameter → Engine ----------
    private void Send(EngineParam p, double v) => _engine.Commands.TryEnqueue(EngineCommand.Set(p, v));

    partial void OnDroneChanged(bool value) => Send(EngineParam.Drone, value ? 1 : 0);

    partial void OnVoiceLimitChanged(int value)
    {
        Send(EngineParam.VoiceLimit, value);
        OnPropertyChanged(nameof(MonoText));
    }

    partial void OnTimeSliceChanged(bool value) => Send(EngineParam.VoiceMix, value ? 1 : 0);

    partial void OnSliceMsChanged(double value) => Send(EngineParam.SliceMs, value);

    partial void OnAttackMsChanged(double value) => Send(EngineParam.Attack, value / 1000);

    partial void OnDecayMsChanged(double value) => Send(EngineParam.Decay, value / 1000);

    partial void OnSustainChanged(double value) => Send(EngineParam.Sustain, value);

    partial void OnReleaseMsChanged(double value) => Send(EngineParam.Release, value / 1000);

    partial void OnGlideMsChanged(double value) => Send(EngineParam.Glide, value / 1000);

    partial void OnGlideLegatoChanged(bool value) => Send(EngineParam.GlideLegato, value ? 1 : 0);

    partial void OnUnisonChanged(int value) => Send(EngineParam.Unison, value);

    partial void OnUnisonDetuneChanged(double value) => Send(EngineParam.UnisonDetune, value);

    partial void OnVelocitySensitivityChanged(double value) => Send(EngineParam.VelocitySensitivity, value);

    partial void OnPitchBendRangeChanged(double value) => Send(EngineParam.PitchBendRange, value);
}
