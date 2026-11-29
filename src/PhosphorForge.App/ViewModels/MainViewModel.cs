using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.App.Services;
using PhosphorForge.Core;

namespace PhosphorForge.App.ViewModels;

/// <summary>ViewModel des Hauptfensters.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    public MainViewModel(AudioViewModel audio, ScopeViewModel scope, SceneViewModel scene, SynthViewModel synth, ModulationViewModel modulation, TimelineViewModel timeline, ProjectViewModel project, PresetBrowserViewModel presets, AudioTrackViewModel track, RecordingViewModel recording, ExportViewModel export)
    {
        Project = project;
        Presets = presets;
        Track = track;
        Recording = recording;
        Export = export;
        project.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ProjectViewModel.DisplayName))
            {
                OnPropertyChanged(nameof(Title));
            }
        };
        Timeline = timeline;
        Modulation = modulation;
        Synth = synth;
        Audio = audio;
        Scope = scope;
        Scene = scene;
    }

    public SceneViewModel Scene { get; }

    public SynthViewModel Synth { get; }

    public ModulationViewModel Modulation { get; }

    public TimelineViewModel Timeline { get; }

    public ProjectViewModel Project { get; }

    public PresetBrowserViewModel Presets { get; }

    public AudioTrackViewModel Track { get; }

    public RecordingViewModel Recording { get; }

    public ExportViewModel Export { get; }

    public string Title => $"{Project.DisplayName} – {AppInfo.Name} {AppInfo.Version}";

    public AudioViewModel Audio { get; }

    public ScopeViewModel Scope { get; }

    [ObservableProperty]
    private bool _isTimelineVisible = true;

    [RelayCommand]
    private void ToggleTimeline() => IsTimelineVisible = !IsTimelineVisible;

    /// <summary>Die View öffnet daraufhin den Export-Dialog.</summary>
    public event EventHandler? ExportRequested;

    [RelayCommand]
    private void OpenExport() => ExportRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Zuletzt benutzte Geräte übernehmen (beim Start).</summary>
    public void ApplyDeviceSettings(DeviceSettings d)
    {
        if (Audio.Devices.FirstOrDefault(x => x.Id == d.AudioDeviceId) is { } device)
        {
            Audio.SelectedDevice = device;
        }

        Audio.Exclusive = d.Exclusive;
        if (Audio.SampleRates.Contains(d.SampleRate))
        {
            Audio.SampleRate = d.SampleRate;
        }

        if (Audio.BufferSizes.Contains(d.BufferSize))
        {
            Audio.BufferSize = d.BufferSize;
        }

        Synth.Octave = Math.Clamp(d.KeyboardOctave, 0, 8);
        Synth.MidiChannelIndex = Math.Clamp(d.MidiChannelIndex, 0, Synth.MidiChannels.Count - 1);
        if (d.MidiDevice.Length > 0 && Synth.MidiDevices.Contains(d.MidiDevice))
        {
            Synth.SelectedMidiDevice = d.MidiDevice;
        }
    }

    /// <summary>Aktuelle Geräte für die Einstellungen.</summary>
    public DeviceSettings CaptureDeviceSettings() => new()
    {
        AudioDeviceId = Audio.SelectedDevice?.Id ?? string.Empty,
        Exclusive = Audio.Exclusive,
        SampleRate = Audio.SampleRate,
        BufferSize = Audio.BufferSize,
        MidiDevice = Synth.MidiDevices.IndexOf(Synth.SelectedMidiDevice) > 0 ? Synth.SelectedMidiDevice : string.Empty,
        MidiChannelIndex = Synth.MidiChannelIndex,
        KeyboardOctave = Synth.Octave,
    };
}
