using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.Core;

namespace PhosphorForge.App.ViewModels;

/// <summary>ViewModel des Hauptfensters.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    public MainViewModel(AudioViewModel audio, ScopeViewModel scope, SceneViewModel scene, SynthViewModel synth, ModulationViewModel modulation, TimelineViewModel timeline)
    {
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

    public string Title => $"{AppInfo.Name} {AppInfo.Version}";

    public AudioViewModel Audio { get; }

    public ScopeViewModel Scope { get; }

    [ObservableProperty]
    private bool _isTimelineVisible = true;

    [RelayCommand]
    private void ToggleTimeline() => IsTimelineVisible = !IsTimelineVisible;
}
