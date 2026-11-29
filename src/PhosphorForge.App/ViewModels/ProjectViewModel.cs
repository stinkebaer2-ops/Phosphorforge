using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.App.Services;
using PhosphorForge.Core.Infrastructure;
using PhosphorForge.Core.Project;

namespace PhosphorForge.App.ViewModels;

/// <summary>
/// Projektverwaltung: Neu/Öffnen/Speichern, Undo/Redo für alle Änderungen, Autosave und
/// Wiederherstellung nach einem Absturz.
/// <para>
/// Änderungen werden über Schnappschüsse erkannt: alle 250 ms wird der Projektzustand als JSON gelesen.
/// Ist er zweimal hintereinander gleich (der Regler steht still) und anders als der letzte
/// festgehaltene Stand, entsteht ein Undo-Eintrag. So landet jede Änderung – egal über welchen Weg
/// (Maus, Tastatur, MIDI) – im Verlauf, und ein Regler-Zug ist genau ein Eintrag.
/// </para>
/// </summary>
public sealed partial class ProjectViewModel : ObservableObject
{
    public const string ProjectFilter = "PhosphorForge-Projekt (*.pfproj)|*.pfproj";
    private const string AutosaveFile = "autosave.pfproj";
    private const string SessionLockFile = "session.lock";

    private readonly ProjectStateMapper _mapper;
    private readonly TimelineViewModel _timeline;
    private readonly AudioTrackViewModel _track;
    private readonly SettingsService _settings;
    private readonly IUserDialogs _dialogs;
    private readonly ILog _log;
    private readonly AppPaths _paths;
    private readonly DispatcherTimer _trackTimer;
    private readonly DispatcherTimer _autosaveTimer;
    private readonly ProjectDocument _defaults;
    private readonly string _defaultsJson;

    private string _baseline;     // zuletzt festgehaltener Stand (Undo-Basis)
    private string _lastPoll;     // Stand beim letzten Abfragen (Stillstands-Erkennung)
    private string _savedJson;    // Stand der Datei auf der Platte (für „ungespeichert“)
    private string _autosavedJson;
    private bool _applying;
    private bool _autosaveRunning;

    public ProjectViewModel(
        SceneViewModel scene,
        AudioViewModel audio,
        SynthViewModel synth,
        ModulationViewModel modulation,
        ScopeViewModel scope,
        TimelineViewModel timeline,
        AudioTrackViewModel track,
        SettingsService settings,
        IUserDialogs dialogs,
        ILog log,
        AppPaths paths,
        CrashHandler crashHandler)
    {
        _mapper = new ProjectStateMapper(scene, audio, synth, modulation, scope, timeline, track);
        _track = track;
        _timeline = timeline;
        _settings = settings;
        _dialogs = dialogs;
        _log = log;
        _paths = paths;

        // Der Startzustand dient als Vorlage für „Neu“ und für fehlende Teile älterer Dateien.
        _defaultsJson = CaptureJson();
        _defaults = ProjectSerializer.FromJson(_defaultsJson);
        _baseline = _lastPoll = _savedJson = _autosavedJson = _defaultsJson;

        Undo.Changed += (_, _) => OnUndoChanged();
        foreach (var r in settings.Current.RecentProjects)
        {
            RecentProjects.Add(r);
        }

        _trackTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Poll(), Dispatcher.CurrentDispatcher);
        _trackTimer.Start();
        var minutes = Math.Clamp(settings.Current.AutosaveMinutes, 0, 60);
        _autosaveTimer = new DispatcherTimer(TimeSpan.FromMinutes(Math.Max(minutes, 1)), DispatcherPriority.Background, (_, _) => Autosave(), Dispatcher.CurrentDispatcher);
        if (minutes > 0)
        {
            _autosaveTimer.Start();
        }

        crashHandler.RegisterRescueAction(RescueSave);
    }

    public UndoService Undo { get; } = new();

    public ObservableCollection<string> RecentProjects { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private string? _currentPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private bool _isDirty;

    [ObservableProperty]
    private string _undoText = "Rückgängig";

    [ObservableProperty]
    private string _redoText = "Wiederholen";

    public string Name => CurrentPath is null ? "Unbenannt" : Path.GetFileNameWithoutExtension(CurrentPath);

    /// <summary>Für die Titelleiste: Name plus Stern bei ungespeicherten Änderungen.</summary>
    public string DisplayName => Name + (IsDirty ? " *" : string.Empty);

    public bool HasRecentProjects => RecentProjects.Count > 0;

    // ---------- Zustand lesen/schreiben ----------
    public string CaptureJson() => ProjectSerializer.ToJson(_mapper.Capture(Name));

    /// <summary>Wendet einen Stand an, ohne dass daraus ein eigener Undo-Eintrag wird.</summary>
    private void ApplyJson(string json, bool keepTimeline = false) => ApplyDocument(ProjectSerializer.FromJson(json), keepTimeline);

    private void ApplyDocument(ProjectDocument doc, bool keepTimeline)
    {
        _applying = true;
        try
        {
            _mapper.Apply(doc, _defaults, keepTimeline);
        }
        finally
        {
            _applying = false;
        }

        _baseline = _lastPoll = CaptureJson();
        UpdateDirty();
    }

    /// <summary>Führt eine programmgesteuerte Änderung aus und trägt sie als einen Undo-Schritt ein.</summary>
    public void RunUndoable(string description, Action change)
    {
        Flush();
        var before = _baseline;
        change();
        var after = CaptureJson();
        if (after != before)
        {
            Undo.Record(new SnapshotCommand(description, before, after, json => ApplyJson(json)));
        }

        _baseline = _lastPoll = after;
        UpdateDirty();
    }

    /// <summary>Szenen-Preset anwenden (Noten und Automation bleiben).</summary>
    public void ApplyScenePreset(ProjectDocument doc, string presetName) =>
        RunUndoable($"Preset „{presetName}“", () =>
        {
            _applying = true;
            try
            {
                _mapper.Apply(doc, _defaults, keepTimeline: true);
            }
            finally
            {
                _applying = false;
            }
        });

    /// <summary>Aktuellen Stand als Dokument (frische Kopie, z. B. für Szenen-Presets).</summary>
    public ProjectDocument CaptureCopy() => ProjectSerializer.FromJson(CaptureJson());

    // ---------- Änderungen erkennen ----------
    private void Poll()
    {
        if (_applying)
        {
            return;
        }

        // Während der Wiedergabe mit Automation bewegen sich Regler von selbst: das ist keine
        // Bearbeitung. Der Stand wird still übernommen, damit kein Undo-Eintrag pro Bewegung entsteht.
        if (_timeline.IsPlaying && _timeline.AutomationActive && _timeline.Model.Lanes.Any(l => l.Enabled && l.Points.Count > 0))
        {
            _baseline = _lastPoll = CaptureJson();
            UpdateDirty();
            return;
        }

        // Solange eine Maustaste gedrückt ist, läuft vermutlich ein Zug am Regler.
        if (Mouse.LeftButton == MouseButtonState.Pressed)
        {
            return;
        }

        var now = CaptureJson();
        if (now != _lastPoll)
        {
            _lastPoll = now;
            UpdateDirty(now);
            return;
        }

        Commit(now);
    }

    /// <summary>Offene Änderung sofort festhalten (vor Undo, Speichern, Laden).</summary>
    public void Flush()
    {
        if (!_applying)
        {
            Commit(CaptureJson());
        }
    }

    private void Commit(string now)
    {
        _lastPoll = now;
        if (now != _baseline)
        {
            var before = _baseline;
            _baseline = now;
            Undo.Record(new SnapshotCommand(ProjectChange.Describe(before, now), before, now, json => ApplyJson(json)));
        }

        UpdateDirty(now);
    }

    private void UpdateDirty(string? now = null)
    {
        IsDirty = (now ?? _baseline) != _savedJson;
        DoUndoCommand.NotifyCanExecuteChanged();
    }

    private void OnUndoChanged()
    {
        UndoText = Undo.UndoDescription is { } u ? $"Rückgängig: {u}" : "Rückgängig";
        RedoText = Undo.RedoDescription is { } r ? $"Wiederholen: {r}" : "Wiederholen";
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    // ---------- Befehle ----------
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void DoUndo()
    {
        Flush();
        Undo.Undo();
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void DoRedo()
    {
        Flush();
        Undo.Redo();
    }

    // Kurze Namen für die Bindungen (UndoCommand/RedoCommand).
    public IRelayCommand UndoCommand => DoUndoCommand;

    public IRelayCommand RedoCommand => DoRedoCommand;

    private bool CanUndo() => Undo.CanUndo || (!_applying && _lastPoll != _baseline);

    private bool CanRedo() => Undo.CanRedo;

    [RelayCommand]
    private void New()
    {
        if (!ConfirmDiscard())
        {
            return;
        }

        StopTransport();
        ApplyJson(_defaultsJson);
        Undo.Clear();
        CurrentPath = null;
        MarkSaved();
    }

    [RelayCommand]
    private void Open()
    {
        if (!ConfirmDiscard())
        {
            return;
        }

        if (_dialogs.OpenFile("Projekt öffnen", ProjectFilter) is { } path)
        {
            OpenPath(path, confirmed: true);
        }
    }

    [RelayCommand]
    private void OpenRecent(string? path)
    {
        if (path is not null)
        {
            OpenPath(path, confirmed: false);
        }
    }

    /// <summary>Öffnet ein Projekt (z. B. per Doppelklick auf die Datei oder aus der Liste).</summary>
    public bool OpenPath(string path, bool confirmed)
    {
        if (!confirmed && !ConfirmDiscard())
        {
            return false;
        }

        var warnings = new List<string>();
        ProjectDocument doc;
        try
        {
            doc = ProjectSerializer.LoadFile(path, warnings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _log.Warn("Projekt {Path} konnte nicht geöffnet werden: {Message}", path, ex.Message);
            _dialogs.Error($"Das Projekt konnte nicht geöffnet werden:\n{ex.Message}", "Projekt öffnen");
            if (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                _settings.RemoveRecent(path);
                RefreshRecent();
            }

            return false;
        }

        StopTransport();
        ApplyDocument(doc, keepTimeline: false);
        Undo.Clear();
        CurrentPath = path;
        MarkSaved();
        _settings.AddRecent(path);
        RefreshRecent();
        _log.Info("Projekt geöffnet: {Path}", path);
        if (warnings.Count > 0)
        {
            _dialogs.Info("Einige Teile des Projekts konnten nicht übernommen werden:\n\n• " + string.Join("\n• ", warnings), "Projekt öffnen");
        }

        return true;
    }

    [RelayCommand]
    private void Save() => SaveCore(CurrentPath);

    [RelayCommand]
    private void SaveAs() => SaveCore(null);

    private bool SaveCore(string? path)
    {
        path ??= _dialogs.SaveFile("Projekt speichern", ProjectFilter, Name + ".pfproj");
        if (path is null)
        {
            return false;
        }

        Flush();
        var previous = CurrentPath;
        try
        {
            CurrentPath = path; // Name im Dokument = Dateiname
            ProjectSerializer.SaveFile(_mapper.Capture(Name), path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CurrentPath = previous;
            _log.Warn("Projekt {Path} konnte nicht gespeichert werden: {Message}", path, ex.Message);
            _dialogs.Error($"Das Projekt konnte nicht gespeichert werden:\n{ex.Message}", "Speichern");
            return false;
        }

        MarkSaved();
        _settings.AddRecent(path);
        RefreshRecent();
        _log.Info("Projekt gespeichert: {Path}", path);
        return true;
    }

    private void MarkSaved()
    {
        _savedJson = _baseline = _lastPoll = CaptureJson();
        IsDirty = false;
        OnUndoChanged();
    }

    /// <summary>Fragt bei ungespeicherten Änderungen nach. false = Vorgang abbrechen.</summary>
    public bool ConfirmDiscard()
    {
        Flush();
        if (!IsDirty)
        {
            return true;
        }

        return _dialogs.AskYesNoCancel($"Änderungen an „{Name}“ speichern?", "PhosphorForge") switch
        {
            true => SaveCore(CurrentPath),
            false => true,
            null => false,
        };
    }

    private void RefreshRecent()
    {
        RecentProjects.Clear();
        foreach (var r in _settings.Current.RecentProjects)
        {
            RecentProjects.Add(r);
        }

        OnPropertyChanged(nameof(HasRecentProjects));
    }

    private void StopTransport()
    {
        if (_timeline.IsPlaying)
        {
            _timeline.StopCommand.Execute(null);
        }
    }

    // ---------- Autosave & Wiederherstellung ----------
    private string AutosavePath => Path.Combine(_paths.Autosave, AutosaveFile);

    private string LockPath => Path.Combine(_paths.Autosave, SessionLockFile);

    /// <summary>Beim Start: Absturz der letzten Sitzung erkennen und Wiederherstellung anbieten.</summary>
    public void StartSession()
    {
        var crashed = File.Exists(LockPath) && File.Exists(AutosavePath);
        try
        {
            Directory.CreateDirectory(_paths.Autosave);
            File.WriteAllText(LockPath, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn("Sitzungsdatei konnte nicht angelegt werden: {Message}", ex.Message);
        }

        if (!crashed)
        {
            return;
        }

        var when = File.GetLastWriteTime(AutosavePath);
        if (!_dialogs.AskYesNo(
                $"PhosphorForge wurde beim letzten Mal nicht normal beendet.\n\nDen automatisch gesicherten Stand vom {when:g} wiederherstellen?",
                "Wiederherstellung"))
        {
            return;
        }

        try
        {
            var doc = ProjectSerializer.LoadFile(AutosavePath);
            ApplyDocument(doc, keepTimeline: false);
            Undo.Clear();
            CurrentPath = null;
            _savedJson = string.Empty; // gilt als ungespeichert
            UpdateDirty();
            _log.Info("Autosave wiederhergestellt");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _log.Warn("Autosave konnte nicht gelesen werden: {Message}", ex.Message);
            _dialogs.Error($"Die Sicherung konnte nicht gelesen werden:\n{ex.Message}", "Wiederherstellung");
        }
    }

    /// <summary>Normales Beenden: Sitzungsmarke und Sicherung entfernen.</summary>
    public void EndSession()
    {
        _trackTimer.Stop();
        _autosaveTimer.Stop();
        TryDelete(LockPath);
        TryDelete(AutosavePath);
    }

    private void Autosave()
    {
        if (_autosaveRunning || _applying)
        {
            return;
        }

        var json = CaptureJson();
        if (json == _autosavedJson || json == _savedJson)
        {
            return;
        }

        // Daten auf dem UI-Thread einfrieren, Schreiben im Hintergrund.
        var doc = ProjectSerializer.FromJson(json);
        doc.AudioData = _track.Data; // nicht im JSON
        var path = AutosavePath;
        _autosaveRunning = true;
        Task.Run<string?>(() =>
        {
            try
            {
                ProjectSerializer.SaveFile(doc, path);
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return ex.Message;
            }
        }).ContinueWith(
            t =>
            {
                _autosaveRunning = false;
                if (t.Result is { } error)
                {
                    _log.Warn("Autosave fehlgeschlagen: {Message}", error);
                }
                else
                {
                    _autosavedJson = json;
                }
            },
            TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Notfall-Sicherung aus dem Absturz-Handler (synchron, ohne Rückfragen).</summary>
    private void RescueSave()
    {
        try
        {
            var doc = ProjectSerializer.FromJson(CaptureJson());
            doc.AudioData = _track.Data;
            ProjectSerializer.SaveFile(doc, AutosavePath);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Notfall-Sicherung fehlgeschlagen");
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn("{Path} konnte nicht gelöscht werden: {Message}", path, ex.Message);
        }
    }
}
