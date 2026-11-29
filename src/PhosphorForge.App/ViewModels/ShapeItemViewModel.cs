using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.ViewModels;

/// <summary>Eine Shape in der Liste und im Inspector.</summary>
public sealed partial class ShapeItemViewModel : ObservableObject
{
    private readonly Action _changed;

    public ShapeItemViewModel(ShapeDefinition model, Action changed)
    {
        Model = model;
        _changed = changed;
        _name = model.Name;
        _enabled = model.Enabled;
        foreach (var p in model.Type.AllParams)
        {
            Params.Add(new ParamViewModel(model, p, changed));
        }

        foreach (var t in model.Type.TextParams.Where(p => p.Kind != TextParamKind.Data))
        {
            TextParams.Add(new TextParamViewModel(model, t, changed));
        }

        Effects = new EffectChainViewModel(model.Effects, master: false, changed);
    }

    /// <summary>Effektkette dieser Shape.</summary>
    public EffectChainViewModel Effects { get; }

    public ShapeDefinition Model { get; }

    public string TypeName => Model.Type.Title;

    public ObservableCollection<ParamViewModel> Params { get; } = [];

    public ObservableCollection<TextParamViewModel> TextParams { get; } = [];

    public bool HasTextParams => TextParams.Count > 0;

    public bool IsFormula => Model.Type is FormulaShapeType;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private bool _enabled;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private bool _hasAnyError;

    partial void OnNameChanged(string value) => Model.Name = value;

    partial void OnEnabledChanged(bool value)
    {
        Model.Enabled = value;
        _changed();
    }

    /// <summary>Übernimmt Meldungen des Compilers (Formelfehler).</summary>
    public void ApplyDiagnostics(IEnumerable<ShapeDiagnostic> diagnostics)
    {
        var mine = diagnostics.Where(d => d.ShapeId == Model.Id).ToList();
        Error = mine.FirstOrDefault(d => d.TextKey is null)?.Message;
        foreach (var t in TextParams)
        {
            var d = mine.FirstOrDefault(x => x.TextKey == t.Key);
            t.Error = d is null ? null : (d.Position is { } pos ? L.F("Zeichen {0}: {1}", pos + 1, d.Message) : d.Message);
        }

        HasAnyError = mine.Count > 0;
    }
}

/// <summary>Ein Zahlenparameter (Regler) einer Shape.</summary>
public sealed partial class ParamViewModel : ObservableObject, IResettable
{
    private readonly ShapeDefinition _shape;
    private readonly Action _changed;

    public ParamViewModel(ShapeDefinition shape, ParamDescriptor descriptor, Action changed)
    {
        _shape = shape;
        Descriptor = descriptor;
        _changed = changed;
    }

    public ParamDescriptor Descriptor { get; }

    public Guid ShapeId => _shape.Id;

    public string Key => Descriptor.Key;

    public string Label => Descriptor.Label;

    public string Group => Descriptor.GroupTitle;

    public double Min => Descriptor.Min;

    public double Max => Descriptor.Max;

    public double SmallChange => Descriptor.IsInteger ? 1 : (Max - Min) / 200;

    public bool IsInteger => Descriptor.IsInteger;

    public double Value
    {
        get => _shape.Get(Descriptor.Key);
        set
        {
            var old = _shape.Get(Descriptor.Key);
            _shape.Set(Descriptor.Key, value);
            if (Math.Abs(old - _shape.Get(Descriptor.Key)) > 1e-12)
            {
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayValue));
                OnPropertyChanged(nameof(ChoiceIndex));
                _changed();
            }
        }
    }

    public string DisplayValue => HasChoices
        ? Descriptor.ChoiceTitles![Math.Clamp((int)Math.Round(Value), 0, Descriptor.Choices!.Count - 1)]
        : IsInteger ? $"{Value:0}{Descriptor.Unit}" : $"{Value:0.###}{Descriptor.Unit}";

    /// <summary>Auswahlparameter (z. B. Körper, Ausrichtung) werden als Liste statt als Regler gezeigt.</summary>
    public bool HasChoices => Descriptor.Choices is { Count: > 0 };

    public IReadOnlyList<string>? Choices => Descriptor.ChoiceTitles;

    public int ChoiceIndex
    {
        get => (int)Math.Round(Value);
        set
        {
            // Eine leere Liste meldet -1 zurück; das darf keinen Wert verändern.
            if (HasChoices && value >= 0)
            {
                Value = value;
            }
        }
    }

    /// <summary>Doppelklick-Reset auf den Standardwert.</summary>
    public void Reset() => Value = Descriptor.Default;
}

/// <summary>Ein Textparameter (Formel oder Text) einer Shape.</summary>
public sealed partial class TextParamViewModel : ObservableObject
{
    private readonly ShapeDefinition _shape;
    private readonly Action _changed;

    public TextParamViewModel(ShapeDefinition shape, TextParamDescriptor descriptor, Action changed)
    {
        _shape = shape;
        Descriptor = descriptor;
        _changed = changed;
    }

    public TextParamDescriptor Descriptor { get; }

    public string Key => Descriptor.Key;

    public string Label => Descriptor.Label;

    public bool IsFormula => Descriptor.Kind == TextParamKind.Formula;

    /// <summary>Text-Shapes dürfen mehrzeilig sein (Enter = neue Zeile), Formeln nicht.</summary>
    public bool AcceptsReturn => Descriptor.Kind == TextParamKind.Text;

    public string Text
    {
        get => _shape.GetText(Descriptor.Key);
        set
        {
            if (value == Text)
            {
                return;
            }

            _shape.SetText(Descriptor.Key, value);
            OnPropertyChanged();
            _changed();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error is not null;
}
