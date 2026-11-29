using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Timeline;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.ViewModels;

/// <summary>Ein mögliches Ziel für eine Automationsspur.</summary>
public sealed record AutomationTargetOption(string Name, AutomationTargetKind Kind, Guid ShapeId = default, string? Key = null, int Index = 0)
{
    public override string ToString() => Name;

    public bool Matches(AutomationLane lane) => lane.Kind == Kind && lane.Kind switch
    {
        AutomationTargetKind.ShapeParam => lane.ShapeId == ShapeId && lane.Key == Key,
        AutomationTargetKind.Macro => lane.Index == Index,
        _ => true,
    };
}

/// <summary>Eine Automationsspur in der Timeline.</summary>
public sealed partial class AutomationLaneViewModel : ObservableObject
{
    public AutomationLaneViewModel(TimelineViewModel owner, AutomationLane lane)
    {
        Owner = owner;
        Lane = lane;
        _enabled = lane.Enabled;
    }

    public TimelineViewModel Owner { get; }

    public AutomationLane Lane { get; }

    /// <summary>Anzeigename (Ziel). Fehlt das Ziel (z. B. Shape gelöscht), steht das in der Spur.</summary>
    public string Title => Owner.TargetOptions.FirstOrDefault(o => o.Matches(Lane))?.Name ?? L.T("(Ziel fehlt)");

    [ObservableProperty]
    private bool _enabled;

    partial void OnEnabledChanged(bool value)
    {
        Lane.Enabled = value;
        Owner.Touch();
    }

    public void RefreshTitle() => OnPropertyChanged(nameof(Title));
}

/// <summary>
/// Timeline: Transport (Play/Pause/Stopp/Seek), Tempo, Takt, Loop, Metronom, Piano-Roll und Automation.
/// Noten laufen sample-genau im Audio-Thread (Sequencer); Automation wird etwa 30-mal pro Sekunde
/// ausgewertet und setzt die Regler der App – dadurch sieht man die Bewegung direkt in der Oberfläche.
/// </summary>
public sealed partial class TimelineViewModel : ObservableObject
{
    private readonly SignalEngine _engine;
    private readonly SceneViewModel _scene;
    private readonly ModulationViewModel _modulation;
    private readonly AudioViewModel _audio;
    private readonly SynthViewModel _synth;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _previewTimer;
    private int _previewNote = -1;
    private int _syncHold; // Ticks, in denen der Audio-Thread einen gerade gesendeten Befehl noch nicht gesehen haben kann

    public TimelineViewModel(SignalEngine engine, SceneViewModel scene, ModulationViewModel modulation, AudioViewModel audio, SynthViewModel synth)
    {
        _engine = engine;
        _scene = scene;
        _modulation = modulation;
        _audio = audio;
        _synth = synth;

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Normal, (_, _) => OnTick(), Dispatcher.CurrentDispatcher);
        _timer.Start();
        _previewTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(220), DispatcherPriority.Normal, (_, _) => EndPreview(), Dispatcher.CurrentDispatcher);

        scene.Shapes.CollectionChanged += OnShapesChanged;
        foreach (var s in scene.Shapes)
        {
            s.PropertyChanged += OnShapePropertyChanged;
        }

        RefreshTargets();
        Load(new TimelineModel());
    }

    public TimelineModel Model { get; private set; } = new();

    /// <summary>Notenliste der Piano-Roll (direkt das Modell).</summary>
    public IList<NoteEvent> Notes => Model.Notes;

    public ObservableCollection<AutomationLaneViewModel> Lanes { get; } = [];

    public ObservableCollection<AutomationTargetOption> TargetOptions { get; } = [];

    /// <summary>Rasterwerte in Beats (0 = frei).</summary>
    public IReadOnlyList<KeyValuePair<string, double>> SnapOptions { get; } =
    [
        new(L.T("1 Takt"), -1), new("1/4", 1), new("1/8", 0.5), new("1/16", 0.25), new("1/32", 0.125), new(L.T("1/4 Triole"), 1.0 / 3), new(L.T("1/8 Triole"), 1.0 / 6), new(L.T("frei"), 0),
    ];

    [ObservableProperty]
    private AutomationTargetOption? _targetToAdd;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SnapBeats))]
    private double _snapSetting = 0.25;

    /// <summary>Tatsächliches Raster in Beats ("1 Takt" hängt von der Taktart ab).</summary>
    public double SnapBeats => SnapSetting < 0 ? BeatsPerBar : SnapSetting;

    [ObservableProperty]
    private double _bpm = 120;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SnapBeats))]
    private int _beatsPerBar = 4;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScrollMax))]
    private double _lengthBeats = 32;

    [ObservableProperty]
    private bool _loopEnabled = true;

    [ObservableProperty]
    private double _loopStart;

    [ObservableProperty]
    private double _loopEnd = 16;

    [ObservableProperty]
    private bool _metronome;

    [ObservableProperty]
    private double _metronomeVolume = 0.3;

    /// <summary>Automation während der Wiedergabe anwenden.</summary>
    [ObservableProperty]
    private bool _automationActive = true;

    /// <summary>Ansicht folgt dem Abspielkopf.</summary>
    [ObservableProperty]
    private bool _follow = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleBeats), nameof(ScrollMax))]
    private double _pixelsPerBeat = 40;

    [ObservableProperty]
    private double _scrollBeats;

    /// <summary>Breite der Ansicht in Pixeln (von der Ansicht gesetzt).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleBeats), nameof(ScrollMax))]
    private double _viewWidth = 750;

    /// <summary>Sichtbare Breite in Beats (für Abspielkopf-Folgen und Scrollleiste).</summary>
    public double VisibleBeats => Math.Max(1, (ViewWidth - 110) / Math.Max(PixelsPerBeat, 1));

    /// <summary>Größter Scrollwert: Stückende plus etwas Luft.</summary>
    public double ScrollMax => Math.Max(0, LengthBeats + 4 - VisibleBeats);

    [ObservableProperty]
    private double _playhead;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayPauseText))]
    private bool _isPlaying;

    [ObservableProperty]
    private string _positionText = "1.1.000";

    /// <summary>Wird bei jeder Modelländerung erhöht – die Timeline-Ansichten zeichnen dann neu.</summary>
    [ObservableProperty]
    private int _revision;

    public string PlayPauseText => IsPlaying ? "⏸" : "▶";

    /// <summary>Wird nach jeder inhaltlichen Änderung ausgelöst (Undo/Autosave ab M11).</summary>
    public event EventHandler? Changed;

    /// <summary>Übernimmt ein Arrangement (z. B. aus einem Projekt).</summary>
    public void Load(TimelineModel model)
    {
        Model = model;
        foreach (var lane in model.Lanes)
        {
            lane.Sort();
        }

        Bpm = model.Bpm;
        BeatsPerBar = model.BeatsPerBar;
        LengthBeats = model.LengthBeats;
        LoopEnabled = model.LoopEnabled;
        LoopStart = model.LoopStart;
        LoopEnd = model.LoopEnd;
        Lanes.Clear();
        foreach (var lane in model.Lanes)
        {
            Lanes.Add(new AutomationLaneViewModel(this, lane));
        }

        OnPropertyChanged(nameof(Notes));
        SendAllToEngine();
        NotesEdited();
    }

    // ---------- Transport ----------
    [RelayCommand]
    private void PlayPause()
    {
        if (IsPlaying)
        {
            Send(new EngineCommand(EngineCommandType.TransportPause, default, 0));
            IsPlaying = false;
            _syncHold = 3;
        }
        else
        {
            _audio.EnsureRunning();
            Send(new EngineCommand(EngineCommandType.TransportPlay, default, 0));
            IsPlaying = true;
            _syncHold = 3;
        }
    }

    /// <summary>Stopp: anhalten und zurück zum Anfang (bzw. Loop-Anfang).</summary>
    [RelayCommand]
    private void Stop()
    {
        Send(new EngineCommand(EngineCommandType.TransportPause, default, 0));
        IsPlaying = false;
        _syncHold = 3;
        Seek(LoopEnabled ? LoopStart : 0);
    }

    [RelayCommand]
    private void Rewind() => Seek(0);

    public void Seek(double beat)
    {
        beat = Math.Max(0, beat);
        Send(new EngineCommand(EngineCommandType.TransportSeek, default, beat));
        Playhead = beat;
        UpdatePositionText(beat);
        ApplyAutomation(beat); // Regler springen sofort auf den Wert an der neuen Stelle
    }

    // ---------- Noten ----------

    /// <summary>Piano-Roll hat Noten geändert: Sequenz neu bauen und an den Audio-Thread geben.</summary>
    public void NotesEdited()
    {
        _engine.SetSequence(CompiledSequence.Create(Model.Notes, LengthBeats));
        Touch();
    }

    [RelayCommand]
    private void ClearNotes()
    {
        if (Model.Notes.Count == 0)
        {
            return;
        }

        Model.Notes.Clear();
        NotesEdited();
    }

    /// <summary>Note kurz anspielen (beim Setzen in der Piano-Roll).</summary>
    public void PreviewNote(int note)
    {
        if (IsPlaying)
        {
            return; // während der Wiedergabe würde das Vorhören stören
        }

        EndPreview();
        _audio.EnsureRunning();
        _synth.NoteOn(note, 0.7);
        _previewNote = note;
        _previewTimer.Start();
    }

    private void EndPreview()
    {
        _previewTimer.Stop();
        if (_previewNote >= 0)
        {
            _synth.NoteOff(_previewNote);
            _previewNote = -1;
        }
    }

    // ---------- Automation ----------
    [RelayCommand]
    private void AddLane()
    {
        if (TargetToAdd is not { } target)
        {
            return;
        }

        var lane = new AutomationLane { Kind = target.Kind, ShapeId = target.ShapeId, Key = target.Key, Index = target.Index };

        // Startpunkt mit dem aktuellen Wert, damit sich beim Anlegen nichts verstellt.
        if (CurrentNormalized(lane) is { } v)
        {
            lane.Points.Add(new AutomationPoint { Beat = 0, Value = v });
        }

        Model.Lanes.Add(lane);
        Lanes.Add(new AutomationLaneViewModel(this, lane));
        Touch();
    }

    [RelayCommand]
    private void RemoveLane(AutomationLaneViewModel? lane)
    {
        if (lane is null)
        {
            return;
        }

        Model.Lanes.Remove(lane.Lane);
        Lanes.Remove(lane);
        Touch();
    }

    /// <summary>Eine Spur wurde in der Ansicht bearbeitet.</summary>
    public void LaneEdited()
    {
        Touch();
        if (!IsPlaying)
        {
            ApplyAutomation(Playhead);
        }
    }

    /// <summary>Modell geändert: neu zeichnen und melden.</summary>
    public void Touch()
    {
        Revision++;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private double? CurrentNormalized(AutomationLane lane) => lane.Kind switch
    {
        AutomationTargetKind.ShapeParam => Automation.ShapeNormalized(_scene.Model, lane),
        AutomationTargetKind.Macro => lane.Index < _modulation.Macros.Count ? _modulation.Macros[lane.Index].Value : null,
        AutomationTargetKind.DroneFrequency => Automation.DroneNormalized(_audio.Frequency),
        AutomationTargetKind.Size => _audio.ShapeSize,
        AutomationTargetKind.Volume => _audio.Volume,
        _ => null,
    };

    /// <summary>Setzt alle aktiven Spuren auf ihren Wert an <paramref name="beat"/> – über die normalen Regler.</summary>
    private void ApplyAutomation(double beat)
    {
        if (!AutomationActive)
        {
            return;
        }

        foreach (var (lane, v) in Automation.Evaluate(Model, beat))
        {
            switch (lane.Kind)
            {
                case AutomationTargetKind.ShapeParam:
                    if (Automation.ShapeValue(_scene.Model, lane, v) is { } value
                        && _scene.Shapes.FirstOrDefault(s => s.Model.Id == lane.ShapeId)?.Params.FirstOrDefault(p => p.Key == lane.Key) is { } param)
                    {
                        param.Value = value; // ParamViewModel vergleicht selbst und kompiliert nur bei Änderung
                    }

                    break;
                case AutomationTargetKind.Macro:
                    if (lane.Index >= 0 && lane.Index < _modulation.Macros.Count)
                    {
                        _modulation.Macros[lane.Index].Value = v;
                    }

                    break;
                case AutomationTargetKind.DroneFrequency:
                    _audio.Frequency = Math.Round(Automation.DroneHz(v), 2);
                    break;
                case AutomationTargetKind.Size:
                    _audio.ShapeSize = v;
                    break;
                case AutomationTargetKind.Volume:
                    _audio.Volume = v;
                    break;
            }
        }
    }

    private void OnShapesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var s in e.OldItems?.OfType<ShapeItemViewModel>() ?? [])
        {
            s.PropertyChanged -= OnShapePropertyChanged;
        }

        foreach (var s in e.NewItems?.OfType<ShapeItemViewModel>() ?? [])
        {
            s.PropertyChanged += OnShapePropertyChanged;
        }

        RefreshTargets();
    }

    // Umbenennen einer Shape ändert die Spurnamen.
    private void OnShapePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShapeItemViewModel.Name))
        {
            RefreshTargets();
        }
    }

    /// <summary>Zielliste neu aufbauen (Shapes hinzugefügt/entfernt/umbenannt).</summary>
    [RelayCommand]
    private void RefreshTargets()
    {
        var keep = TargetToAdd;
        TargetOptions.Clear();
        for (var i = 0; i < _modulation.Macros.Count; i++)
        {
            TargetOptions.Add(new AutomationTargetOption(L.F("Makro {0}", i + 1), AutomationTargetKind.Macro, Index: i));
        }

        TargetOptions.Add(new AutomationTargetOption(L.T("Dauerton-Frequenz"), AutomationTargetKind.DroneFrequency));
        TargetOptions.Add(new AutomationTargetOption(L.T("Bildgröße"), AutomationTargetKind.Size));
        TargetOptions.Add(new AutomationTargetOption(L.T("Lautstärke"), AutomationTargetKind.Volume));
        foreach (var shape in _scene.Shapes)
        {
            foreach (var p in shape.Params)
            {
                TargetOptions.Add(new AutomationTargetOption($"{shape.Name}: {p.Label}", AutomationTargetKind.ShapeParam, shape.Model.Id, p.Key));
            }
        }

        TargetToAdd = TargetOptions.FirstOrDefault(o => o == keep) ?? TargetOptions.FirstOrDefault();
        foreach (var lane in Lanes)
        {
            lane.RefreshTitle();
        }
    }

    // ---------- Abspielkopf ----------
    private void OnTick()
    {
        var t = _engine.Transport;
        var playing = t.IsPlaying;
        if (_syncHold > 0)
        {
            _syncHold--;
        }
        else
        {
            IsPlaying = playing; // z. B. Ende des Stücks ohne Loop
        }

        if (!playing)
        {
            return;
        }

        var pos = t.Position;
        Playhead = pos;
        UpdatePositionText(pos);
        ApplyAutomation(pos);

        if (Follow && (pos < ScrollBeats || pos > ScrollBeats + (VisibleBeats * 0.9)))
        {
            ScrollBeats = Math.Max(0, pos - (VisibleBeats * 0.1));
        }
    }

    private void UpdatePositionText(double beat)
    {
        var bpb = Math.Max(1, BeatsPerBar);
        var bar = (int)Math.Floor(beat / bpb);
        var inBar = beat - (bar * bpb);
        var b = (int)Math.Floor(inBar);
        var ticks = (int)Math.Floor((inBar - b) * 1000);
        PositionText = string.Create(CultureInfo.InvariantCulture, $"{bar + 1}.{b + 1}.{ticks:000}");
    }

    // ---------- Eigenschaften → Modell und Engine ----------
    partial void OnBpmChanged(double value)
    {
        if ((double.IsFinite(value) ? Math.Clamp(value, 20, 400) : 120) is var c && c != value)
        {
            Bpm = c;
            return;
        }

        Model.Bpm = Math.Clamp(value, 20, 400);
        SendParam(EngineParam.Bpm, Model.Bpm);
        Touch();
    }

    partial void OnBeatsPerBarChanged(int value)
    {
        if (Math.Clamp(value, 1, 16) is var c && c != value)
        {
            BeatsPerBar = c;
            return;
        }

        Model.BeatsPerBar = Math.Clamp(value, 1, 16);
        SendParam(EngineParam.BeatsPerBar, Model.BeatsPerBar);
        UpdatePositionText(Playhead);
        Touch();
    }

    partial void OnLengthBeatsChanged(double value)
    {
        if ((double.IsFinite(value) ? Math.Clamp(value, 1, 10000) : 32) is var c && c != value)
        {
            LengthBeats = c;
            return;
        }

        Model.LengthBeats = Math.Clamp(value, 1, 10000);
        SendParam(EngineParam.SongEnd, Model.LengthBeats);
        NotesEdited();
    }

    partial void OnLoopEnabledChanged(bool value)
    {
        Model.LoopEnabled = value;
        SendParam(EngineParam.LoopEnabled, value ? 1 : 0);
        Touch();
    }

    partial void OnLoopStartChanged(double value)
    {
        Model.LoopStart = Math.Max(0, value);
        SendParam(EngineParam.LoopStart, Model.LoopStart);
        Touch();
    }

    partial void OnLoopEndChanged(double value)
    {
        Model.LoopEnd = Math.Max(0, value);
        SendParam(EngineParam.LoopEnd, Model.LoopEnd);
        Touch();
    }

    partial void OnMetronomeChanged(bool value) => SendParam(EngineParam.Metronome, value ? 1 : 0);

    partial void OnMetronomeVolumeChanged(double value) => SendParam(EngineParam.MetronomeVolume, value);

    partial void OnAutomationActiveChanged(bool value)
    {
        if (value)
        {
            ApplyAutomation(Playhead);
        }
    }

    private void SendAllToEngine()
    {
        SendParam(EngineParam.Bpm, Model.Bpm);
        SendParam(EngineParam.BeatsPerBar, Model.BeatsPerBar);
        SendParam(EngineParam.SongEnd, Model.LengthBeats);
        SendParam(EngineParam.LoopEnabled, Model.LoopEnabled ? 1 : 0);
        SendParam(EngineParam.LoopStart, Model.LoopStart);
        SendParam(EngineParam.LoopEnd, Model.LoopEnd);
        SendParam(EngineParam.Metronome, Metronome ? 1 : 0);
        SendParam(EngineParam.MetronomeVolume, MetronomeVolume);
    }

    private void SendParam(EngineParam p, double v) => Send(EngineCommand.Set(p, v));

    private void Send(EngineCommand c) => _engine.Commands.TryEnqueue(c);
}
