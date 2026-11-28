using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PhosphorForge.App.Services;
using PhosphorForge.App.ViewModels;

namespace PhosphorForge.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private GridLength _lastTimelineHeight = new(160);

    public MainWindow(MainViewModel viewModel, ScopeController scope)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Scope.PaintSurface += (_, e) => scope.Render(e.Canvas, e.Width, e.Height);
        viewModel.Scope.FpsSource = () => Scope.FramesPerSecond;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Leertaste = Play/Stopp, außer beim Tippen in Textfeldern oder Bedienen von Listen.
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None
            && e.OriginalSource is not TextBox and not ComboBox and not ComboBoxItem and not ToggleButton)
        {
            _viewModel.Audio.TogglePlayCommand.Execute(null);
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.Audio.Dispose();
        base.OnClosed(e);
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
