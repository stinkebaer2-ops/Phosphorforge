using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PhosphorForge.App.Controls;
using PhosphorForge.App.Services;
using PhosphorForge.App.ViewModels;

namespace PhosphorForge.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private const long MaxImportBytes = 20L * 1024 * 1024;
    private readonly ScopeController _scope;
    private GridLength _lastTimelineHeight = new(230);
    private bool _strokeActive;

    public MainWindow(MainViewModel viewModel, ScopeController scope)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _scope = scope;
        ParamMenu.Host = viewModel.Modulation;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.Scene.PropertyChanged += OnScenePropertyChanged;
        PianoKeys.NotePressed += (_, k) => viewModel.Synth.NoteOn(k.Note, k.Velocity);
        PianoKeys.NoteReleased += (_, k) => viewModel.Synth.NoteOff(k.Note);
        viewModel.Synth.NoteDisplayChanged += (_, n) => PianoKeys.SetActive(n.Note, n.On);
        Scope.PaintSurface += (_, e) => scope.Render(e.Canvas, e.Width, e.Height);
        viewModel.Scope.FpsSource = () => Scope.FramesPerSecond;
        viewModel.ExportRequested += (_, _) => new ExportWindow(viewModel.Export) { Owner = this }.ShowDialog();
        Loaded += OnLoaded;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Leertaste = Timeline abspielen/anhalten, außer beim Tippen in Textfeldern oder Bedienen von Listen.
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None
            && e.OriginalSource is not TextBox and not ComboBox and not ComboBoxItem and not ToggleButton)
        {
            _viewModel.Timeline.PlayPauseCommand.Execute(null);
            e.Handled = true;
            return;
        }

        // PC-Tastatur als Klaviatur – nicht beim Tippen und nicht mit Strg/Alt (Shortcuts).
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0
            && e.OriginalSource is not TextBox
            && _viewModel.Synth.HandleKeyDown(e.Key, e.IsRepeat))
        {
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        // Loslassen immer auswerten, auch wenn der Fokus inzwischen gewechselt hat.
        if (_viewModel.Synth.HandleKeyUp(e.Key) && e.OriginalSource is not TextBox)
        {
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyUp(e);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        // Fenster verliert den Fokus: KeyUp käme nie an → keine hängenden Töne.
        _viewModel.Synth.Panic();
        base.OnDeactivated(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Ungespeicherte Änderungen: speichern, verwerfen oder Schließen abbrechen.
        if (!_viewModel.Project.ConfirmDiscard())
        {
            e.Cancel = true;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.Recording.Stop();
        _viewModel.Export.CancelRunning();
        _viewModel.Project.EndSession();
        _viewModel.Synth.Dispose();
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

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        _viewModel.Project.StartSession();

        // Doppelklick auf eine .pfproj-Datei: Pfad kommt als Argument.
        var args = Environment.GetCommandLineArgs();
        if (args.Length > 1 && args[1].EndsWith(".pfproj", StringComparison.OrdinalIgnoreCase) && File.Exists(args[1]))
        {
            _viewModel.Project.OpenPath(args[1], confirmed: false);
        }
    }

    private void OnExitClick(object sender, RoutedEventArgs e) => Close();

    // ---------- Timeline ----------
    private void OnTimelineSeek(object? sender, double beat) => _viewModel.Timeline.Seek(beat);

    private void OnPianoRollEdited(object? sender, EventArgs e) => _viewModel.Timeline.NotesEdited();

    private void OnPianoRollPreview(object? sender, int note) => _viewModel.Timeline.PreviewNote(note);

    private void OnPianoRollSizeChanged(object sender, SizeChangedEventArgs e) => _viewModel.Timeline.ViewWidth = e.NewSize.Width;

    private void OnLaneEdited(object? sender, EventArgs e) => _viewModel.Timeline.LaneEdited();

    // ---------- Import (SVG, OBJ) ----------
    private void OnImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importieren",
            Filter = "Grafik oder 3D-Modell (*.svg;*.obj)|*.svg;*.obj|SVG-Grafik (*.svg)|*.svg|3D-Modell (*.obj)|*.obj",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        string content;
        try
        {
            var info = new FileInfo(dialog.FileName);
            if (info.Length > MaxImportBytes)
            {
                MessageBox.Show(this, "Die Datei ist größer als 20 MB und wird nicht importiert.", "Importieren", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            content = File.ReadAllText(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Die Datei konnte nicht gelesen werden:\n{ex.Message}", "Importieren", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var name = Path.GetFileNameWithoutExtension(dialog.FileName);
        var message = string.Equals(Path.GetExtension(dialog.FileName), ".obj", StringComparison.OrdinalIgnoreCase)
            ? _viewModel.Scene.ImportObj(content, name)
            : _viewModel.Scene.ImportSvg(content, name);
        if (message is not null)
        {
            MessageBox.Show(this, message, "Importieren", MessageBoxButton.OK, MessageBoxImage.Information);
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
