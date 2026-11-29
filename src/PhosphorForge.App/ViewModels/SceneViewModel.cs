using System.Collections.ObjectModel;
using System.Numerics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Import;
using PhosphorForge.Core.Infrastructure;
using PhosphorForge.Core.Meshes;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.ViewModels;

/// <summary>
/// Die aktuelle Szene: Shape-Liste, Auswahl und Szenen-Einstellungen. Jede Änderung wird (kurz
/// entprellt) neu kompiliert und an die Engine übergeben; die Engine blendet weich über.
/// </summary>
public sealed partial class SceneViewModel : ObservableObject
{
    private readonly SignalEngine _engine;
    private readonly ILog _log;
    private readonly DispatcherTimer _compileTimer;

    public SceneViewModel(SignalEngine engine, ILog log)
    {
        _engine = engine;
        _log = log;
        _compileTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Normal, (_, _) => CompileNow(), Dispatcher.CurrentDispatcher);
        _compileTimer.Stop();

        ShapeTypes = ShapeRegistry.All.OrderBy(t => t.Category == "Formel").ThenBy(t => t.Title, StringComparer.CurrentCulture).ToList();
        Model = new Scene { Name = L.T("Szene 1") };
        AddShapeInternal(ShapeRegistry.Create("circle"));
        SelectedShape = Shapes.FirstOrDefault();
        _engine.SetImmediate(EngineParam.Oversampling, _oversampling);
        CompileNow();
    }

    public Scene Model { get; private set; }

    public IReadOnlyList<ShapeType> ShapeTypes { get; }

    public ObservableCollection<ShapeItemViewModel> Shapes { get; } = [];

    public IReadOnlyList<int> OversamplingOptions { get; } = [1, 2, 4];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveShapeCommand), nameof(DuplicateShapeCommand), nameof(MoveUpCommand), nameof(MoveDownCommand))]
    private ShapeItemViewModel? _selectedShape;

    [ObservableProperty]
    private string _sceneName = L.T("Szene 1");

    [ObservableProperty]
    private bool _optimizePaths = true;

    [ObservableProperty]
    private double _blankingSpeed = 6;

    [ObservableProperty]
    private double _cornerDwell;

    [ObservableProperty]
    private int _oversampling = 2;

    [ObservableProperty]
    private string _compileInfo = string.Empty;

    /// <summary>Auswahl im „Shape hinzufügen“-Menü; setzt sich nach dem Hinzufügen zurück.</summary>
    public ShapeType? ShapeTypeToAdd
    {
        get => null;
        set
        {
            if (value is not null)
            {
                AddShape(value);
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Ersetzt die Szene (z. B. beim Laden eines Presets/Projekts).</summary>
    public void Load(Scene scene)
    {
        Model = scene;
        Shapes.Clear();
        foreach (var s in scene.Shapes)
        {
            Shapes.Add(new ShapeItemViewModel(s, ScheduleCompile));
        }

        SceneName = scene.Name;
        OptimizePaths = scene.Render.OptimizePaths;
        BlankingSpeed = scene.Render.BlankingSpeed;
        CornerDwell = scene.Render.CornerDwell;
        SelectedShape = Shapes.FirstOrDefault();
        CompileNow();
    }

    [RelayCommand]
    private void AddShape(ShapeType? type)
    {
        if (type is null)
        {
            return;
        }

        var shape = ShapeRegistry.Create(type.Id, UniqueName(type.Title));
        SelectedShape = AddShapeInternal(shape);
        ScheduleCompile();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void RemoveShape()
    {
        var item = SelectedShape!;
        var index = Shapes.IndexOf(item);
        Model.Shapes.Remove(item.Model);
        Shapes.Remove(item);
        SelectedShape = Shapes.Count == 0 ? null : Shapes[Math.Min(index, Shapes.Count - 1)];
        ScheduleCompile();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DuplicateShape()
    {
        var copy = SelectedShape!.Model.Clone();
        copy.Name = UniqueName(copy.Name);
        var index = Shapes.IndexOf(SelectedShape) + 1;
        Model.Shapes.Insert(index, copy);
        var vm = new ShapeItemViewModel(copy, ScheduleCompile);
        Shapes.Insert(index, vm);
        SelectedShape = vm;
        ScheduleCompile();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void MoveUp() => Move(-1);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void MoveDown() => Move(1);

    [RelayCommand]
    private static void ResetParam(object? param) => (param as IResettable)?.Reset();

    /// <summary>
    /// Legt eine SVG-Shape mit dem Dateiinhalt an. Gibt eine Meldung zurück, wenn die Datei nicht
    /// (oder nur teilweise) verwendbar ist; null = alles in Ordnung.
    /// </summary>
    public string? ImportSvg(string content, string sourceName)
    {
        var result = SvgImporter.Import(content);
        if (result.Paths.Paths.Count == 0)
        {
            return string.Join(Environment.NewLine, result.Warnings);
        }

        var shape = ShapeRegistry.Create("svg", UniqueName(sourceName));
        shape.SetText(SvgShapeType.SvgKey, content);
        shape.SetText(SvgShapeType.SourceNameKey, sourceName);
        SelectedShape = AddShapeInternal(shape);
        ScheduleCompile();
        return result.Warnings.Count == 0 ? null : string.Join(Environment.NewLine, result.Warnings);
    }

    /// <summary>Legt eine OBJ-Shape an. Meldung wie bei <see cref="ImportSvg"/>.</summary>
    public string? ImportObj(string content, string sourceName)
    {
        var data = ObjMeshShapeType.Parse(content);
        if (data.IsEmpty)
        {
            return string.Join(Environment.NewLine, data.Warnings);
        }

        var shape = ShapeRegistry.Create("obj", UniqueName(sourceName));
        shape.SetText(ObjMeshShapeType.ObjKey, content);
        shape.SetText(ObjMeshShapeType.SourceNameKey, sourceName);
        var warnings = data.Warnings.ToList();
        var edges = MeshEdges.Build(data.Vertices, data.Faces, data.Lines, shape.GetF("featureAngle")).Count;
        if (edges > ObjMeshShapeType.MaxEdges)
        {
            warnings.Add(L.F("Das Modell hat {0:N0} Kanten; gezeichnet werden die ersten {1:N0}. Ein höherer „Kanten-Filter“ oder ein einfacheres Modell sieht meist besser aus.", edges, ObjMeshShapeType.MaxEdges));
        }

        SelectedShape = AddShapeInternal(shape);
        ScheduleCompile();
        return warnings.Count == 0 ? null : string.Join(Environment.NewLine, warnings);
    }

    // ---------- Freihand-Zeichnen auf dem Scope ----------
    // Eine Zeichensitzung (Modus an → aus) füllt genau eine neue Freihand-Shape; jeder Mausstrich
    // wird ein eigener Teilpfad. Koordinaten kommen bereits in Scope-Einheiten (−1…1, Y nach oben).
    private const float MinPointDistance = 0.004f;
    private readonly List<List<Vector2>> _drawStrokes = [];
    private ShapeItemViewModel? _drawTarget;

    [ObservableProperty]
    private bool _isDrawing;

    partial void OnIsDrawingChanged(bool value)
    {
        _drawTarget = null;
        _drawStrokes.Clear();
    }

    public void BeginStroke(Vector2 p)
    {
        if (_drawTarget is null || !Shapes.Contains(_drawTarget))
        {
            _drawStrokes.Clear();
            var shape = ShapeRegistry.Create("freehand", UniqueName(L.T("Zeichnung")));
            shape.SetText(FreehandShapeType.PointsKey, string.Empty);
            _drawTarget = AddShapeInternal(shape);
            SelectedShape = _drawTarget;
        }

        _drawStrokes.Add([p]);
    }

    public void ContinueStroke(Vector2 p)
    {
        if (_drawStrokes.Count == 0)
        {
            return;
        }

        var stroke = _drawStrokes[^1];
        if (Vector2.Distance(stroke[^1], p) >= MinPointDistance)
        {
            stroke.Add(p);
            UpdateDrawing();
        }
    }

    public void EndStroke()
    {
        if (_drawStrokes.Count > 0 && _drawStrokes[^1].Count < 2)
        {
            _drawStrokes.RemoveAt(_drawStrokes.Count - 1);
        }

        UpdateDrawing();
    }

    private void UpdateDrawing()
    {
        if (_drawTarget is null)
        {
            return;
        }

        _drawTarget.Model.SetText(FreehandShapeType.PointsKey, FreehandShapeType.Serialize(_drawStrokes.Where(s => s.Count >= 2)));
        ScheduleCompile();
    }

    partial void OnSceneNameChanged(string value) => Model.Name = value;

    partial void OnOptimizePathsChanged(bool value)
    {
        Model.Render.OptimizePaths = value;
        ScheduleCompile();
    }

    partial void OnBlankingSpeedChanged(double value)
    {
        Model.Render.BlankingSpeed = value;
        ScheduleCompile();
    }

    partial void OnCornerDwellChanged(double value)
    {
        Model.Render.CornerDwell = value;
        ScheduleCompile();
    }

    partial void OnOversamplingChanged(int value) =>
        _engine.Commands.TryEnqueue(EngineCommand.Set(EngineParam.Oversampling, value));

    private bool HasSelection() => SelectedShape is not null;

    private void Move(int delta)
    {
        var item = SelectedShape!;
        var i = Shapes.IndexOf(item);
        var j = i + delta;
        if (j < 0 || j >= Shapes.Count)
        {
            return;
        }

        Shapes.Move(i, j);
        Model.Shapes.RemoveAt(i);
        Model.Shapes.Insert(j, item.Model);
        SelectedShape = item;
        ScheduleCompile();
    }

    /// <summary>Fügt eine Kopie einer Shape hinzu (z. B. aus einem Preset), mit neuen Ids und eindeutigem Namen.</summary>
    public void AddShapeCopy(ShapeDefinition template, string name)
    {
        var copy = template.Clone();
        copy.Name = UniqueName(string.IsNullOrWhiteSpace(name) ? copy.Type.Title : name);
        copy.Effects = [.. template.Effects.Select(e => e.Clone())];
        SelectedShape = AddShapeInternal(copy);
        ScheduleCompile();
    }

    private ShapeItemViewModel AddShapeInternal(ShapeDefinition shape)
    {
        Model.Shapes.Add(shape);
        var vm = new ShapeItemViewModel(shape, ScheduleCompile);
        Shapes.Add(vm);
        return vm;
    }

    private string UniqueName(string baseName)
    {
        var name = baseName;
        var n = 2;
        while (Model.Shapes.Any(s => s.Name == name))
        {
            name = $"{baseName} {n++}";
        }

        return name;
    }

    private void ScheduleCompile()
    {
        // Entprellen: schnelle Reglerbewegungen erzeugen höchstens ~60 Kompilierungen pro Sekunde.
        if (!_compileTimer.IsEnabled)
        {
            _compileTimer.Start();
        }
    }

    /// <summary>Zuletzt kompilierte Szene (für die Zuordnung Shape → Abschnitt bei Live-Modulation).</summary>
    public SceneCompileResult? LastCompile { get; private set; }

    /// <summary>Nach jedem Kompilieren (UI-Thread).</summary>
    public event EventHandler? Compiled;

    /// <summary>Optional: liefert eine modulierte Kopie der Szene (Form-Parameter), die statt des Modells kompiliert wird.</summary>
    public Func<Scene, Scene>? Modulate { get; set; }

    /// <summary>Neu kompilieren, weil sich modulierte Form-Parameter geändert haben.</summary>
    public void RecompileForModulation() => CompileNow(quiet: true);

    private void CompileNow() => CompileNow(quiet: false);

    private void CompileNow(bool quiet)
    {
        _compileTimer.Stop();
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var source = Modulate?.Invoke(Model) ?? Model;
            var result = SceneCompiler.Compile(source);
            LastCompile = result;
            _engine.SetScene(result.Scene);
            foreach (var s in Shapes)
            {
                s.ApplyDiagnostics(result.Diagnostics);
            }

            if (!quiet)
            {
                CompileInfo = L.F("{0} aktive Shape(s) · kompiliert in {1:0.0} ms", Model.Shapes.Count(s => s.Enabled), sw.Elapsed.TotalMilliseconds);
            }

            Compiled?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Szene konnte nicht kompiliert werden");
            CompileInfo = L.T("Fehler beim Kompilieren (siehe Log).");
        }
    }
}
