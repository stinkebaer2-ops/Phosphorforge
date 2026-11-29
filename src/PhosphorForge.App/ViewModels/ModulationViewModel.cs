using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.App.Controls;
using PhosphorForge.Audio;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Modulation;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Synth;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.ViewModels;

/// <summary>Eine Modulationsquelle mit Anzeigenamen (für Auswahllisten).</summary>
public sealed record SourceOption(ModSource Source, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// Ein Modulationsziel: entweder ein Engine-Ziel (Tonhöhe, Gesamtbild …) oder ein Shape-Parameter.
/// Gleichheit nur über die Identität, damit Listen neu aufgebaut werden können (Namen ändern sich).
/// </summary>
public sealed class ModTargetOption(string display, EngineModTarget? engine, Guid shapeId, string? key) : IEquatable<ModTargetOption>
{
    public string Display { get; } = display;

    public EngineModTarget? Engine { get; } = engine;

    public Guid ShapeId { get; } = shapeId;

    public string? Key { get; } = key;

    public bool Equals(ModTargetOption? other) =>
        other is not null && other.Engine == Engine && other.ShapeId == ShapeId && other.Key == Key;

    public override bool Equals(object? obj) => Equals(obj as ModTargetOption);

    public override int GetHashCode() => HashCode.Combine(Engine, ShapeId, Key);

    public override string ToString() => Display;
}

/// <summary>Eine Zeile der Modulationsmatrix.</summary>
public sealed partial class ModRouteViewModel(ModulationViewModel owner, ModSource source, ModTargetOption target, double amount) : ObservableObject
{
    [ObservableProperty]
    private ModSource _source = source;

    private ModTargetOption _target = target;

    /// <summary>Null wird ignoriert: WPF schreibt beim Neuaufbau der Zielliste kurz null zurück.</summary>
    public ModTargetOption Target
    {
        get => _target;
        set
        {
            if (value is not null && SetProperty(ref _target, value))
            {
                owner.RoutesChanged();
            }
        }
    }

    /// <summary>Ziel durch eine neu aufgebaute, gleichwertige Option ersetzen (z. B. geänderter Shape-Name).</summary>
    internal void RefreshTarget(ModTargetOption same)
    {
        _target = same;
        OnPropertyChanged(nameof(Target));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AmountText))]
    private double _amount = amount;

    public ModulationViewModel Owner => owner;

    public string AmountText => $"{Amount * 100:+0;-0;0} %";

    partial void OnSourceChanged(ModSource value) => owner.RoutesChanged();

    partial void OnAmountChanged(double value) => owner.RoutesChanged();
}

/// <summary>Ein LFO in der UI.</summary>
public sealed partial class LfoViewModel : ObservableObject
{
    private readonly SignalEngine _engine;

    public LfoViewModel(SignalEngine engine, int index, double rate)
    {
        _engine = engine;
        Index = index;
        _rate = rate;
        Send(EngineParam.LfoRate, rate);
        Send(EngineParam.LfoShape, 0);
        Send(EngineParam.LfoPhase, 0);
        Send(EngineParam.LfoBipolar, 1);
    }

    public int Index { get; }

    public string Title => $"LFO {Index + 1}";

    private static readonly string[] Names =
        [L.T("Sinus"), L.T("Dreieck"), L.T("Sägezahn ↑"), L.T("Sägezahn ↓"), L.T("Rechteck"), L.T("Zufall (Stufen)"), L.T("Zufall (weich)")];

    /// <summary>Instanz-Eigenschaft, weil WPF-Bindungen keine statischen Eigenschaften über den Pfad finden.</summary>
    public IReadOnlyList<string> ShapeNames => Names;

    [ObservableProperty]
    private int _shapeIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RateLog), nameof(RateText))]
    private double _rate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PhaseText))]
    private double _phase;

    [ObservableProperty]
    private bool _bipolar = true;

    [ObservableProperty]
    private double _value;

    /// <summary>Tempo-Regler logarithmisch: 0,01 Hz … 50 Hz.</summary>
    public double RateLog
    {
        get => Math.Log10(Math.Max(Rate, 0.01));
        set => Rate = Math.Round(Math.Pow(10, value), value < 0 ? 3 : 2);
    }

    public string RateText => $"{Rate:0.###} Hz";

    public string PhaseText => L.F("Phase {0:0}°", Phase * 360);

    partial void OnShapeIndexChanged(int value) => Send(EngineParam.LfoShape, value);

    partial void OnRateChanged(double value) => Send(EngineParam.LfoRate, value);

    partial void OnPhaseChanged(double value) => Send(EngineParam.LfoPhase, value);

    partial void OnBipolarChanged(bool value) => Send(EngineParam.LfoBipolar, value ? 1 : 0);

    private void Send(EngineParam p, double v) => _engine.Commands.TryEnqueue(EngineCommand.SetIndexed(p, Index, v));
}

/// <summary>Ein Makro-Regler (0..1), frei benennbar.</summary>
public sealed partial class MacroViewModel(SignalEngine engine, int index) : ObservableObject
{
    public int Index { get; } = index;

    [ObservableProperty]
    private string _name = L.F("Makro {0}", index + 1);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValueText))]
    private double _value;

    public string ValueText => $"{Value * 100:0} %";

    partial void OnValueChanged(double value) => engine.Commands.TryEnqueue(EngineCommand.SetIndexed(EngineParam.Macro, Index, value));
}

/// <summary>Eine MIDI-CC-Zuordnung.</summary>
public sealed record MidiMapping(int Controller, IParamTarget Target)
{
    public string Display => $"CC {Controller} → {Target.Name}";
}

/// <summary>Setzt eine Eigenschaft eines ViewModels (per Reflection) über einen normierten Wert 0..1.</summary>
public sealed class PropertyParamTarget(object source, PropertyInfo property, double min, double max, string name) : IParamTarget
{
    public double Min => min;

    public double Max => max;

    public object Source { get; } = source;

    public string PropertyName => property.Name;

    public string Name { get; } = name;

    public void SetNormalized(double value)
    {
        var v = min + (Math.Clamp(value, 0, 1) * (max - min));
        if (property.PropertyType == typeof(int))
        {
            property.SetValue(Source, (int)Math.Round(v));
        }
        else if (property.PropertyType == typeof(bool))
        {
            property.SetValue(Source, value >= 0.5);
        }
        else
        {
            property.SetValue(Source, v);
        }
    }
}

/// <summary>
/// Modulation: LFOs, Makros, Matrix, MIDI-Learn. Teilt Routen auf in Live-Ziele (Audio-Thread) und
/// Form-Parameter (Neuberechnung mit ~30 Hz, siehe <see cref="GeometryModulation"/>).
/// Ist zugleich der Host für das Regler-Kontextmenü.
/// </summary>
public sealed partial class ModulationViewModel : ObservableObject, IParamMenuHost
{
    private static readonly (EngineModTarget Target, string Name)[] EngineTargetNames =
    [
        (EngineModTarget.Pitch, L.T("Tonhöhe (±24 Halbtöne)")),
        (EngineModTarget.Size, L.T("Bildgröße")),
        (EngineModTarget.Volume, L.T("Lautstärke")),
        (EngineModTarget.OffsetX, L.T("Gesamtbild X")),
        (EngineModTarget.OffsetY, L.T("Gesamtbild Y")),
        (EngineModTarget.Rotation, L.T("Gesamtbild drehen")),
        (EngineModTarget.Scale, L.T("Gesamtbild skalieren")),
    ];

    private readonly SignalEngine _engine;
    private readonly SceneViewModel _scene;
    private readonly DispatcherTimer _timer;
    private IReadOnlyList<Guid> _lastPartIds = [];
    private IReadOnlyList<GeometryRoute> _geometryRoutes = [];
    private IParamTarget? _learnTarget;

    public ModulationViewModel(SignalEngine engine, SceneViewModel scene, IMidiInputService midi)
    {
        _engine = engine;
        _scene = scene;
        double[] rates = [0.5, 2, 0.1, 6];
        for (var i = 0; i < ModulationState.LfoCount; i++)
        {
            Lfos.Add(new LfoViewModel(engine, i, rates[i]));
        }

        for (var i = 0; i < ModulationState.MacroCount; i++)
        {
            Macros.Add(new MacroViewModel(engine, i));
        }

        Sources =
        [
            .. Enumerable.Range(0, 4).Select(i => new SourceOption(ModSource.Lfo1 + i, $"LFO {i + 1}")),
            .. Enumerable.Range(0, 8).Select(i => new SourceOption(ModSource.Macro1 + i, L.F("Makro {0}", i + 1))),
            new SourceOption(ModSource.ModWheel, L.T("Modrad")),
            new SourceOption(ModSource.Velocity, L.T("Anschlag")),
            new SourceOption(ModSource.Envelope, L.T("Hüllkurve")),
            new SourceOption(ModSource.KeyTrack, L.T("Tonhöhe (Key-Track)")),
            new SourceOption(ModSource.PitchBend, "Pitch-Bend"),
        ];

        RefreshTargets();
        scene.Shapes.CollectionChanged += (_, _) => RefreshTargets();
        scene.Compiled += (_, _) => OnSceneCompiled();
        scene.Modulate = ApplyGeometry;
        midi.MessageReceived += OnMidiMessage;

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background, (_, _) => OnTick(), Dispatcher.CurrentDispatcher);
        _timer.Start();
    }

    public ObservableCollection<LfoViewModel> Lfos { get; } = [];

    public ObservableCollection<MacroViewModel> Macros { get; } = [];

    public ObservableCollection<ModRouteViewModel> Routes { get; } = [];

    public ObservableCollection<ModTargetOption> Targets { get; } = [];

    public ObservableCollection<MidiMapping> MidiMappings { get; } = [];

    public IReadOnlyList<SourceOption> Sources { get; }

    [ObservableProperty]
    private string _learnStatus = L.T("Rechtsklick auf einen Regler → „MIDI-Learn“ oder „Modulieren mit …“.");

    [ObservableProperty]
    private bool _isLearning;

    // ---------- Matrix ----------
    [RelayCommand]
    private void AddRoute()
    {
        var target = Targets.FirstOrDefault(t => t.Engine == EngineModTarget.Rotation) ?? Targets.First();
        Routes.Add(new ModRouteViewModel(this, ModSource.Lfo1, target, 0.25));
        RoutesChanged();
    }

    [RelayCommand]
    private void RemoveRoute(ModRouteViewModel? route)
    {
        if (route is not null && Routes.Remove(route))
        {
            RoutesChanged();
        }
    }

    [RelayCommand]
    private void ResetLfos() => _engine.Commands.TryEnqueue(new EngineCommand(EngineCommandType.ResetLfos, default, 0));

    public void AddRoute(ModSource source, ModTargetOption target)
    {
        Routes.Add(new ModRouteViewModel(this, source, target, 0.25));
        RoutesChanged();
        LearnStatus = L.F("Route angelegt: {0} → {1}. Menge unten in der Matrix einstellen.", Sources.First(s => s.Source == source).Name, target.Display);
    }

    /// <summary>Wird bei jeder Matrix-Änderung aufgerufen: Live-Routen an die Engine, Form-Routen merken.</summary>
    internal void RoutesChanged()
    {
        var geometry = new List<GeometryRoute>();
        foreach (var r in Routes)
        {
            if (r.Target.Key is { } key && !ModRanges.TryGetLiveParam(key, out _))
            {
                geometry.Add(new GeometryRoute(r.Source, r.Target.ShapeId, key, r.Amount));
            }
        }

        var hadGeometry = _geometryRoutes.Count > 0;
        _geometryRoutes = geometry;
        SendLiveRoutes();
        if (hadGeometry && geometry.Count == 0)
        {
            _scene.RecompileForModulation(); // auf unmodulierte Form zurück
        }
    }

    private void SendLiveRoutes()
    {
        var partIds = _scene.LastCompile?.PartShapeIds ?? [];
        _lastPartIds = partIds;
        var routes = new List<ModRoute>();
        foreach (var r in Routes)
        {
            if (r.Target.Engine is { } et)
            {
                routes.Add(new ModRoute(r.Source, ModTargetKind.Engine, (int)et, r.Amount));
            }
            else if (r.Target.Key is { } key && ModRanges.TryGetLiveParam(key, out var live))
            {
                var part = IndexOf(partIds, r.Target.ShapeId);
                if (part >= 0 && part < ModulationState.MaxLiveShapes)
                {
                    routes.Add(new ModRoute(r.Source, ModTargetKind.ShapeLive, (part * ModulationState.ShapeLiveParamCount) + (int)live, r.Amount));
                }
            }
        }

        _engine.Modulation.SetRoutes(new ModRouteTable(routes));
    }

    private void OnSceneCompiled()
    {
        // Abschnitts-Indizes ändern sich, wenn Shapes hinzukommen, wegfallen oder umsortiert werden.
        var ids = _scene.LastCompile?.PartShapeIds ?? [];
        if (!ids.SequenceEqual(_lastPartIds))
        {
            SendLiveRoutes();
        }
    }

    private Scene ApplyGeometry(Scene scene) =>
        GeometryModulation.Apply(scene, _geometryRoutes, s => _engine.ModMonitor.Get(s));

    private void OnTick()
    {
        foreach (var l in Lfos)
        {
            l.Value = _engine.ModMonitor.Get(ModSource.Lfo1 + l.Index);
        }

        if (_geometryRoutes.Count > 0)
        {
            _scene.RecompileForModulation();
        }
    }

    private void RefreshTargets()
    {
        Targets.Clear();
        foreach (var (t, name) in EngineTargetNames)
        {
            Targets.Add(new ModTargetOption(name, t, Guid.Empty, null));
        }

        foreach (var s in _scene.Shapes)
        {
            foreach (var p in s.Params)
            {
                Targets.Add(new ModTargetOption($"{s.Name}: {p.Label}", null, s.Model.Id, p.Key));
            }
        }

        // Routen auf gelöschte Shapes entfernen, die übrigen auf die neuen Optionen umhängen.
        var removed = false;
        for (var i = Routes.Count - 1; i >= 0; i--)
        {
            var match = Targets.FirstOrDefault(t => t.Equals(Routes[i].Target));
            if (match is null)
            {
                Routes.RemoveAt(i);
                removed = true;
            }
            else
            {
                Routes[i].RefreshTarget(match);
            }
        }

        if (removed)
        {
            RoutesChanged();
        }
    }

    private static int IndexOf(IReadOnlyList<Guid> ids, Guid id)
    {
        for (var i = 0; i < ids.Count; i++)
        {
            if (ids[i] == id)
            {
                return i;
            }
        }

        return -1;
    }

    // ---------- MIDI-Learn ----------
    public void BeginMidiLearn(IParamTarget target)
    {
        _learnTarget = target;
        IsLearning = true;
        LearnStatus = L.F("MIDI-Learn: jetzt einen Regler am MIDI-Gerät bewegen (für „{0}“) …", target.Name);
    }

    [RelayCommand]
    private void CancelLearn()
    {
        _learnTarget = null;
        IsLearning = false;
        LearnStatus = L.T("MIDI-Learn abgebrochen.");
    }

    [RelayCommand]
    private void RemoveMapping(MidiMapping? mapping)
    {
        if (mapping is not null)
        {
            MidiMappings.Remove(mapping);
        }
    }

    public bool HasMidiMapping(object source, string property) =>
        MidiMappings.Any(m => m.Target is PropertyParamTarget p && ReferenceEquals(p.Source, source) && p.PropertyName == property);

    public void RemoveMidiMapping(object source, string property)
    {
        foreach (var m in MidiMappings.Where(m => m.Target is PropertyParamTarget p && ReferenceEquals(p.Source, source) && p.PropertyName == property).ToList())
        {
            MidiMappings.Remove(m);
        }
    }

    /// <summary>Für MIDI-Learn direkt im Code (ohne Regler).</summary>
    public void HandleControlChange(int controller, int value)
    {
        if (_learnTarget is { } t)
        {
            foreach (var old in MidiMappings.Where(m => m.Controller == controller).ToList())
            {
                MidiMappings.Remove(old);
            }

            MidiMappings.Add(new MidiMapping(controller, t));
            _learnTarget = null;
            IsLearning = false;
            LearnStatus = L.F("Zugeordnet: CC {0} → {1}", controller, t.Name);
            return;
        }

        foreach (var m in MidiMappings)
        {
            if (m.Controller == controller)
            {
                m.Target.SetNormalized(value / 127.0);
            }
        }
    }

    private void OnMidiMessage(object? sender, MidiInputEvent e)
    {
        if (e.Kind == MidiEventKind.ControlChange && e.Data1 is not (MidiRouter.CcSustain or MidiRouter.CcAllNotesOff or MidiRouter.CcAllSoundOff))
        {
            Application.Current?.Dispatcher.BeginInvoke(() => HandleControlChange(e.Data1, e.Data2));
        }
    }

    // ---------- Kontextmenü-Host ----------
    public IReadOnlyList<(ModSource Source, string Name)> MenuSources => Sources.Select(s => (s.Source, s.Name)).ToList();

    public object? ResolveModTarget(object source, string property)
    {
        if (source is ParamViewModel p)
        {
            return Targets.FirstOrDefault(t => t.ShapeId == p.ShapeId && t.Key == p.Key);
        }

        if (source is AudioViewModel)
        {
            EngineModTarget? et = property switch
            {
                nameof(AudioViewModel.FrequencyOctave) => EngineModTarget.Pitch,
                nameof(AudioViewModel.ShapeSize) => EngineModTarget.Size,
                nameof(AudioViewModel.Volume) => EngineModTarget.Volume,
                _ => null,
            };
            return et is null ? null : Targets.FirstOrDefault(t => t.Engine == et);
        }

        return null;
    }

    public void AddRoute(ModSource source, object target)
    {
        if (target is ModTargetOption t)
        {
            AddRoute(source, t);
        }
    }

    public IParamTarget CreateTarget(object source, string property, double min, double max, string name)
    {
        var info = source.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.Public)
            ?? throw new InvalidOperationException($"Eigenschaft {property} nicht gefunden.");
        return new PropertyParamTarget(source, info, min, max, name);
    }
}
