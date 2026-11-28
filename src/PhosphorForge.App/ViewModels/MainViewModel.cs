using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.Core;

namespace PhosphorForge.App.ViewModels;

/// <summary>ViewModel des Hauptfensters.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    public string Title => $"{AppInfo.Name} {AppInfo.Version}";

    [ObservableProperty]
    private bool _isTimelineVisible = true;

    [ObservableProperty]
    private string _statusText = "Bereit";

    [RelayCommand]
    private void ToggleTimeline() => IsTimelineVisible = !IsTimelineVisible;
}
