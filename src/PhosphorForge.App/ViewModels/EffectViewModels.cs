using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.Core.Effects;
using PhosphorForge.Core.Shapes;

namespace PhosphorForge.App.ViewModels;

/// <summary>Alles, was per Doppelklick auf den Standardwert zurückgesetzt werden kann.</summary>
public interface IResettable
{
    void Reset();
}

/// <summary>Ein Parameter eines Effekts (gleiche Eigenschaften wie <see cref="ParamViewModel"/>, damit dieselbe Vorlage passt).</summary>
public sealed partial class EffectParamViewModel(EffectDefinition effect, ParamDescriptor descriptor, Action changed) : ObservableObject, IResettable
{
    /// <summary>Id des Effekts (für gespeicherte MIDI-Zuordnungen).</summary>
    public Guid EffectId => effect.Id;

    public ParamDescriptor Descriptor { get; } = descriptor;

    public string Label => Descriptor.Label;

    public double Min => Descriptor.Min;

    public double Max => Descriptor.Max;

    public double SmallChange => Descriptor.IsInteger ? 1 : (Max - Min) / 200;

    public bool IsInteger => Descriptor.IsInteger;

    public bool HasChoices => Descriptor.Choices is { Count: > 0 };

    public IReadOnlyList<string>? Choices { get; } = descriptor.ChoiceTitles;

    public double Value
    {
        get => effect.Get(Descriptor.Key);
        set
        {
            var old = effect.Get(Descriptor.Key);
            effect.Set(Descriptor.Key, value);
            if (Math.Abs(old - effect.Get(Descriptor.Key)) > 1e-12)
            {
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayValue));
                OnPropertyChanged(nameof(ChoiceIndex));
                changed();
            }
        }
    }

    public int ChoiceIndex
    {
        get => (int)Math.Round(Value);
        set
        {
            if (HasChoices && value >= 0)
            {
                Value = value;
            }
        }
    }

    public string DisplayValue => HasChoices
        ? Descriptor.ChoiceTitles![Math.Clamp((int)Math.Round(Value), 0, Descriptor.Choices!.Count - 1)]
        : IsInteger ? $"{Value:0}{Descriptor.Unit}" : $"{Value:0.###}{Descriptor.Unit}";

    public void Reset() => Value = Descriptor.Default;
}

/// <summary>Ein Effekt in einer Kette.</summary>
public sealed partial class EffectViewModel : ObservableObject
{
    public EffectViewModel(EffectChainViewModel owner, EffectDefinition model)
    {
        Owner = owner;
        Model = model;
        _bypass = model.Bypass;
        foreach (var p in model.Type.Params)
        {
            Params.Add(new EffectParamViewModel(model, p, owner.NotifyChanged));
        }
    }

    public EffectChainViewModel Owner { get; }

    public EffectDefinition Model { get; }

    public string Title => Model.Type.Title;

    public string Description => Model.Type.DescriptionText;

    public ObservableCollection<EffectParamViewModel> Params { get; } = [];

    [ObservableProperty]
    private bool _bypass;

    partial void OnBypassChanged(bool value)
    {
        Model.Bypass = value;
        Owner.NotifyChanged();
    }
}

/// <summary>
/// Eine Effektkette (einer Shape oder Master). Hält das Modell (Liste von Definitionen) und
/// die ViewModels synchron; jede Änderung ruft den Callback (neu kompilieren).
/// </summary>
public sealed partial class EffectChainViewModel : ObservableObject
{
    private readonly List<EffectDefinition> _model;
    private readonly Action _changed;

    public EffectChainViewModel(List<EffectDefinition> model, bool master, Action changed)
    {
        _model = model;
        _changed = changed;
        AvailableTypes = [.. EffectRegistry.All.Where(t => master ? t.ForMaster : t.ForShapes)];
        foreach (var d in model)
        {
            if (EffectRegistry.TryGet(d.TypeId, out _))
            {
                Effects.Add(new EffectViewModel(this, d));
            }
        }
    }

    /// <summary>Ersetzt die ganze Kette (Projekt laden, Undo).</summary>
    public void Reload(IEnumerable<EffectDefinition> definitions)
    {
        _model.Clear();
        Effects.Clear();
        foreach (var d in definitions)
        {
            if (EffectRegistry.TryGet(d.TypeId, out _))
            {
                _model.Add(d);
                Effects.Add(new EffectViewModel(this, d));
            }
        }

        OnPropertyChanged(nameof(HasEffects));
        _changed();
    }

    public IReadOnlyList<EffectType> AvailableTypes { get; }

    public ObservableCollection<EffectViewModel> Effects { get; } = [];

    public bool HasEffects => Effects.Count > 0;

    /// <summary>Auswahl im „Effekt hinzufügen“-Menü; setzt sich nach dem Hinzufügen zurück.</summary>
    public EffectType? TypeToAdd
    {
        get => null;
        set
        {
            if (value is not null)
            {
                Add(value.Id);
                OnPropertyChanged();
            }
        }
    }

    public void Add(string typeId)
    {
        var d = EffectRegistry.Create(typeId);
        _model.Add(d);
        Effects.Add(new EffectViewModel(this, d));
        OnPropertyChanged(nameof(HasEffects));
        _changed();
    }

    [RelayCommand]
    private void Remove(EffectViewModel? effect)
    {
        if (effect is null)
        {
            return;
        }

        _model.Remove(effect.Model);
        Effects.Remove(effect);
        OnPropertyChanged(nameof(HasEffects));
        _changed();
    }

    /// <summary>Effekt an die Position eines anderen verschieben (Drag &amp; Drop).</summary>
    public void Move(EffectViewModel effect, EffectViewModel target)
    {
        var from = Effects.IndexOf(effect);
        var to = Effects.IndexOf(target);
        if (from < 0 || to < 0 || from == to)
        {
            return;
        }

        Effects.Move(from, to);
        _model.RemoveAt(from);
        _model.Insert(to, effect.Model);
        _changed();
    }

    [RelayCommand]
    private void MoveUp(EffectViewModel? effect) => MoveBy(effect, -1);

    [RelayCommand]
    private void MoveDown(EffectViewModel? effect) => MoveBy(effect, 1);

    internal void NotifyChanged() => _changed();

    private void MoveBy(EffectViewModel? effect, int delta)
    {
        if (effect is null)
        {
            return;
        }

        var i = Effects.IndexOf(effect);
        var j = i + delta;
        if (i >= 0 && j >= 0 && j < Effects.Count)
        {
            Move(effect, Effects[j]);
        }
    }
}
