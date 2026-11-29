using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PhosphorForge.App.Controls;
using PhosphorForge.App.Services;
using PhosphorForge.App.ViewModels;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly SettingsService _settings;
    private readonly AppPaths _paths;
    private FullscreenState? _fullscreen;
    private const long MaxImportBytes = 20L * 1024 * 1024;
    private readonly ScopeController _scope;
    private GridLength _lastTimelineHeight = new(230);
    private bool _strokeActive;

    public MainWindow(MainViewModel viewModel, ScopeController scope, SettingsService settings, AppPaths paths)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _settings = settings;
        _paths = paths;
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
        ApplyLayout(settings.Current.Layout);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F1 when Keyboard.Modifiers == ModifierKeys.None:
                ShowShortcuts();
                e.Handled = true;
                return;
            case Key.F11 when Keyboard.Modifiers == ModifierKeys.None:
                ToggleFullscreen();
                e.Handled = true;
                return;
            case Key.Escape when _fullscreen is not null:
                ToggleFullscreen();
                e.Handled = true;
                return;
            case Key.OemComma when Keyboard.Modifiers == ModifierKeys.Control:
                ShowSettings();
                e.Handled = true;
                return;
        }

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
        else
        {
            SaveLayout();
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

        // Doppelklick auf eine .pfproj- oder .pfpreset-Datei: Pfad kommt als Argument.
        var args = Environment.GetCommandLineArgs();
        _viewModel.ApplyDeviceSettings(_settings.Current.Devices);

        if (args.Length > 1 && args[1].EndsWith(".pfproj", StringComparison.OrdinalIgnoreCase) && File.Exists(args[1]))
        {
            _viewModel.Project.OpenPath(args[1], confirmed: false);
        }
        else if (args.Length > 1 && args[1].EndsWith(PhosphorForge.Core.Project.PresetSerializer.Extension, StringComparison.OrdinalIgnoreCase) && File.Exists(args[1]))
        {
            _viewModel.Presets.OpenExternal(args[1]);
        }
        else if (_settings.Current.ShowWelcome && !_viewModel.Project.IsDirty)
        {
            ShowWelcome();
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
            Title = L.T("Importieren"),
            Filter = L.T("Grafik oder 3D-Modell (*.svg;*.obj)|*.svg;*.obj|SVG-Grafik (*.svg)|*.svg|3D-Modell (*.obj)|*.obj"),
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
                MessageBox.Show(this, L.T("Die Datei ist größer als 20 MB und wird nicht importiert."), L.T("Importieren"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            content = File.ReadAllText(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, L.F("Die Datei konnte nicht gelesen werden:\n{0}", ex.Message), L.T("Importieren"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var name = Path.GetFileNameWithoutExtension(dialog.FileName);
        var message = string.Equals(Path.GetExtension(dialog.FileName), ".obj", StringComparison.OrdinalIgnoreCase)
            ? _viewModel.Scene.ImportObj(content, name)
            : _viewModel.Scene.ImportSvg(content, name);
        if (message is not null)
        {
            MessageBox.Show(this, message, L.T("Importieren"), MessageBoxButton.OK, MessageBoxImage.Information);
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

    // ---------- Layout, Vollbild, Dialoge ----------
    private void ApplyLayout(WindowLayout layout)
    {
        if (layout.ResetPending)
        {
            layout.ResetPending = false;
            return;
        }

        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var bounds = new Rect(layout.Left, layout.Top, layout.Width, layout.Height);
        if (layout.Width >= MinWidth && layout.Height >= MinHeight && bounds.Width <= screen.Width + 16 && bounds.Height <= screen.Height + 16
            && screen.IntersectsWith(new Rect(bounds.Left + 40, bounds.Top + 10, Math.Max(1, bounds.Width - 80), 30)))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = bounds.Left;
            Top = bounds.Top;
            Width = bounds.Width;
            Height = bounds.Height;
        }

        if (layout.Maximized)
        {
            WindowState = WindowState.Maximized;
        }

        if (layout.LeftPanelWidth >= LeftColumn.MinWidth)
        {
            LeftColumn.Width = new GridLength(Math.Min(layout.LeftPanelWidth, 600));
        }

        if (layout.RightPanelWidth >= RightColumn.MinWidth)
        {
            RightColumn.Width = new GridLength(Math.Min(layout.RightPanelWidth, 700));
        }

        if (layout.TimelineHeight >= 60)
        {
            _lastTimelineHeight = new GridLength(Math.Min(layout.TimelineHeight, 900));
            TimelineRow.Height = _lastTimelineHeight;
        }

        _viewModel.IsTimelineVisible = layout.TimelineVisible;
    }

    private void SaveLayout()
    {
        var current = _settings.Current;
        current.Devices = _viewModel.CaptureDeviceSettings();
        if (!current.Layout.ResetPending)
        {
            var bounds = _fullscreen?.Bounds ?? (WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds);
            current.Layout = new WindowLayout
            {
                Left = bounds.Left,
                Top = bounds.Top,
                Width = bounds.Width,
                Height = bounds.Height,
                Maximized = (_fullscreen?.State ?? WindowState) == WindowState.Maximized,
                LeftPanelWidth = LeftColumn.ActualWidth,
                RightPanelWidth = RightColumn.ActualWidth,
                TimelineHeight = _viewModel.IsTimelineVisible ? TimelineRow.ActualHeight : _lastTimelineHeight.Value,
                TimelineVisible = _viewModel.IsTimelineVisible,
            };
        }

        _settings.Save();
    }

    private void ToggleFullscreen()
    {
        if (_fullscreen is { } previous)
        {
            _fullscreen = null;
            WindowStyle = previous.Style;
            ResizeMode = previous.Resize;
            WindowState = WindowState.Normal;
            Left = previous.Bounds.Left;
            Top = previous.Bounds.Top;
            Width = previous.Bounds.Width;
            Height = previous.Bounds.Height;
            WindowState = previous.State;
            MainMenu.Visibility = Visibility.Visible;
            return;
        }

        var normal = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        _fullscreen = new FullscreenState(WindowStyle, ResizeMode, WindowState, normal);
        MainMenu.Visibility = Visibility.Collapsed;
        WindowState = WindowState.Normal; // erst „normal“, sonst bleibt die Taskleiste sichtbar
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Maximized;
    }

    private void ShowShortcuts() => new ShortcutsWindow { Owner = this }.ShowDialog();

    private void ShowSettings()
    {
        var window = new SettingsWindow(_settings, _viewModel.Project, _viewModel.Export, _paths) { Owner = this };
        if (window.ShowDialog() == true && window.LanguageChanged)
        {
            MessageBox.Show(this, L.T("Die Sprache wird beim nächsten Start von PhosphorForge umgestellt."), L.T("Einstellungen"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void ShowWelcome()
    {
        var welcome = new WelcomeWindow(_settings) { Owner = this };
        welcome.ShowDialog();
        switch (welcome.Choice)
        {
            case WelcomeChoice.Open:
                _viewModel.Project.OpenCommand.Execute(null);
                break;
            case WelcomeChoice.Recent when welcome.ChosenPath is { } recent:
                _viewModel.Project.OpenPath(recent, confirmed: false);
                break;
            case WelcomeChoice.Demo when welcome.ChosenPath is { } demo:
                _viewModel.Project.OpenTemplate(demo);
                break;
            case WelcomeChoice.Shortcuts:
                ShowShortcuts();
                break;
        }
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) => ShowSettings();

    private void OnFullscreenClick(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void OnShortcutsClick(object sender, RoutedEventArgs e) => ShowShortcuts();

    private void OnWelcomeClick(object sender, RoutedEventArgs e) => ShowWelcome();

    private void OnAboutClick(object sender, RoutedEventArgs e) =>
        MessageBox.Show(
            this,
            L.F("{0} {1}\n\nStudio für Oszilloskop-Musik: Der linke Kanal zeichnet X, der rechte Y.\n\nDaten-Ordner: {2}", PhosphorForge.Core.AppInfo.Name, PhosphorForge.Core.AppInfo.Version, _paths.Root),
            L.T("Über PhosphorForge"),
            MessageBoxButton.OK,
            MessageBoxImage.Information);

    /// <summary>Lasttest der Spezifikation (8 Stimmen, 10 Effekte, 96 kHz, 256 Samples) auf diesem Rechner.</summary>
    private async void OnBenchmarkClick(object sender, RoutedEventArgs e)
    {
        if (!UserConfirmsBenchmark())
        {
            return;
        }

        var previous = Cursor;
        Cursor = Cursors.Wait;
        IsEnabled = false;
        try
        {
            var r = await Task.Run(() => PhosphorForge.Core.Rendering.EngineBenchmark.Run(PhosphorForge.Core.Rendering.EngineBenchmark.StressProject()));
            var passed = r.MeanLoad < PhosphorForge.Core.Rendering.EngineBenchmark.TargetLoad && r.OverloadedBlocks == 0;
            MessageBox.Show(
                this,
                L.F("8 Stimmen, 10 Effekte, {0} kHz, Puffer {1} Samples:\n\nDurchschnitt: {2:0.0} %\nSpitze (99,9 %): {3:0.0} %\nBlöcke über dem Zeitbudget: {4} von {5}\n\nZiel: unter {6:0} % im Durchschnitt, keine Aussetzer.", r.SampleRate / 1000, r.BlockSize, r.MeanLoad * 100, r.P999Load * 100, r.OverloadedBlocks, r.Blocks, PhosphorForge.Core.Rendering.EngineBenchmark.TargetLoad * 100)
                    + "\n\n" + (passed ? L.T("✓ Ziel erreicht.") : L.T("✗ Ziel nicht erreicht. Tipp: Oversampling verringern oder einen größeren Puffer wählen.")),
                L.T("Leistungstest"),
                MessageBoxButton.OK,
                passed ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally
        {
            IsEnabled = true;
            Cursor = previous;
        }
    }

    private bool UserConfirmsBenchmark() =>
        MessageBox.Show(
            this,
            L.T("Der Leistungstest rechnet etwa 5 Sekunden lang ein anspruchsvolles Testprojekt durch und misst, wie viel Rechenzeit die Klang-Engine braucht. Die laufende Ausgabe wird dabei nicht verändert.\n\nJetzt starten?"),
            L.T("Leistungstest"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question) == MessageBoxResult.Yes;

    /// <summary>Fensterzustand vor dem Vollbild.</summary>
    private sealed record FullscreenState(WindowStyle Style, ResizeMode Resize, WindowState State, Rect Bounds);
}
