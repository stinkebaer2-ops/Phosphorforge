using System.ComponentModel;
using System.Windows;
using PhosphorForge.App.ViewModels;

namespace PhosphorForge.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private GridLength _lastTimelineHeight = new(200);

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsTimelineVisible))
        {
            ApplyTimelineVisibility(_viewModel.IsTimelineVisible);
        }
    }

    // Ein-/Ausklappen ist reine View-Logik: Zeilenhöhe merken und wiederherstellen.
    private void ApplyTimelineVisibility(bool visible)
    {
        if (visible)
        {
            TimelineRow.Height = _lastTimelineHeight;
            TimelineSplitterRow.Height = new GridLength(4);
            TimelinePanel.Visibility = Visibility.Visible;
            TimelineSplitter.Visibility = Visibility.Visible;
        }
        else
        {
            _lastTimelineHeight = TimelineRow.Height;
            TimelineRow.Height = new GridLength(0);
            TimelineSplitterRow.Height = new GridLength(0);
            TimelinePanel.Visibility = Visibility.Collapsed;
            TimelineSplitter.Visibility = Visibility.Collapsed;
        }
    }
}
