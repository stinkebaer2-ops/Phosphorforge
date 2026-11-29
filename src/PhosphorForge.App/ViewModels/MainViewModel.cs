using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
}
