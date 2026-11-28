using System.ComponentModel;
using System.IO;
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
    private const long MaxSvgBytes = 20L * 1024 * 1024;
    private readonly ScopeController _scope;
    private GridLength _lastTimelineHeight = new(160);
    private bool _strokeActive;

    public MainWindow(MainViewModel viewModel, ScopeController scope)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _scope = scope;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.Scene.PropertyChanged += OnScenePropertyChanged;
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

    // ---------- SVG-Import ----------
    private void OnImportSvgClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "SVG importieren",
            Filter = "SVG-Grafik (*.svg)|*.svg|Alle Dateien (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        string content;
        try
        {
            var info = new FileInfo(dialog.FileName);
            if (info.Length > MaxSvgBytes)
            {
                MessageBox.Show(this, "Die Datei ist größer als 20 MB und wird nicht importiert.", "SVG importieren", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            content = File.ReadAllText(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Die Datei konnte nicht gelesen werden:\n{ex.Message}", "SVG importieren", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var message = _viewModel.Scene.ImportSvg(content, Path.GetFileNameWithoutExtension(dialog.FileName));
        if (message is not null)
        {
            MessageBox.Show(this, message, "SVG importieren", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    // ---------- Freihand-Zeichnen ----------
    private void OnScopeMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_viewModel.Scene.IsDrawing)
        {
            return;
        }

        _strokeActive = ScopeBorder.CaptureMouse();
        if (_strokeActive)
        {
            _viewModel.Scene.BeginStroke(ToSignal(e));
            e.Handled = true;
        }
    }

    private void OnScopeMouseMove(object sender, MouseEventArgs e)
    {
        if (_strokeActive)
        {
            _viewModel.Scene.ContinueStroke(ToSignal(e));
        }
    }

    private void OnScopeMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_strokeActive)
        {
            ScopeBorder.ReleaseMouseCapture();
        }
    }

    private void OnScopeLostCapture(object sender, MouseEventArgs e)
    {
        if (_strokeActive)
        {
            _strokeActive = false;
            _viewModel.Scene.EndStroke();
        }
    }

    private System.Numerics.Vector2 ToSignal(MouseEventArgs e)
    {
        var p = e.GetPosition(Scope);
        return _scope.ToSignal(p.X, p.Y, Scope.ActualWidth, Scope.ActualHeight);
    }

    private void OnScenePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SceneViewModel.IsDrawing))
        {
            ScopeBorder.Cursor = _viewModel.Scene.IsDrawing ? Cursors.Pen : null;
        }
    }
}
