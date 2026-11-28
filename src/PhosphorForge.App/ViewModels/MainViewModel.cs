using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.Core;

namespace PhosphorForge.App.ViewModels;

/// <summary>ViewModel des Hauptfensters.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    public MainViewModel(AudioViewModel audio, ScopeViewModel scope)
    {
        Audio = audio;
        Scope = scope;
    }

    public string Title => $"{AppInfo.Name} {AppInfo.Version}";

    public AudioViewModel Audio { get; }

    public ScopeViewModel Scope { get; }

    [ObservableProperty]
    private bool _isTimelineVisible = true;

    [RelayCommand]
    private void ToggleTimeline() => IsTimelineVisible = !IsTimelineVisible;
}
