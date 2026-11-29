using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PhosphorForge.Core.Modulation;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.Controls;

/// <summary>Ein per MIDI steuerbares Ziel (normierter Wert 0..1).</summary>
public interface IParamTarget
{
    string Name { get; }

    void SetNormalized(double value);
}

/// <summary>Stellt die Funktionen des Regler-Kontextmenüs bereit (MIDI-Learn, Modulation).</summary>
public interface IParamMenuHost
{
    IReadOnlyList<(ModSource Source, string Name)> MenuSources { get; }

    /// <summary>Modulationsziel zu einer gebundenen Eigenschaft oder null, wenn nicht modulierbar.</summary>
    object? ResolveModTarget(object source, string property);

    void AddRoute(ModSource source, object target);

    IParamTarget CreateTarget(object source, string property, double min, double max, string name);

    void BeginMidiLearn(IParamTarget target);

    bool HasMidiMapping(object source, string property);

    void RemoveMidiMapping(object source, string property);
}

/// <summary>
/// Kontextmenü für jeden Regler (per Style an alle Slider gehängt): Standardwert, MIDI-Learn,
/// Zuordnung entfernen, „Modulieren mit …“. Das Ziel wird aus der Bindung des Reglers ermittelt.
/// </summary>
public static class ParamMenu
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(ParamMenu), new PropertyMetadata(false, OnIsEnabledChanged));

    /// <summary>Wird beim Start vom Hauptfenster gesetzt.</summary>
    public static IParamMenuHost? Host { get; set; }

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Slider slider)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            // Platzhalter, damit ContextMenuOpening überhaupt ausgelöst wird; Inhalt wird jedes Mal neu gebaut.
            slider.ContextMenu ??= new ContextMenu();
            slider.ContextMenuOpening += OnOpening;
        }
        else
        {
            slider.ContextMenuOpening -= OnOpening;
        }
    }

    private static void OnOpening(object sender, ContextMenuEventArgs e)
    {
        var slider = (Slider)sender;
        var menu = slider.ContextMenu ?? new ContextMenu();
        menu.Items.Clear();
        var host = Host;
        var binding = BindingOperations.GetBindingExpression(slider, System.Windows.Controls.Primitives.RangeBase.ValueProperty);
        var source = binding?.ResolvedSource;
        var property = binding?.ResolvedSourcePropertyName;
        var name = FindLabel(slider, source);

        if (source is ViewModels.IResettable resettable)
        {
            menu.Items.Add(Item(L.T("Auf Standardwert zurücksetzen"), resettable.Reset));
        }

        if (host is not null && source is not null && property is not null)
        {
            var min = slider.Minimum;
            var max = slider.Maximum;
            menu.Items.Add(Item(L.T("MIDI-Learn …"), () => host.BeginMidiLearn(host.CreateTarget(source, property, min, max, name))));
            if (host.HasMidiMapping(source, property))
            {
                menu.Items.Add(Item(L.T("MIDI-Zuordnung entfernen"), () => host.RemoveMidiMapping(source, property)));
            }

            var target = host.ResolveModTarget(source, property);
            var modulate = new MenuItem { Header = L.T("Modulieren mit"), IsEnabled = target is not null };
            if (target is null)
            {
                modulate.ToolTip = L.T("Dieser Regler ist nicht modulierbar.");
            }
            else
            {
                foreach (var (src, srcName) in host.MenuSources)
                {
                    var s = src;
                    modulate.Items.Add(Item(srcName, () => host.AddRoute(s, target)));
                }
            }

            menu.Items.Add(new Separator());
            menu.Items.Add(modulate);
        }

        if (menu.Items.Count == 0)
        {
            e.Handled = true; // nichts anzubieten → kein leeres Menü
            return;
        }

        slider.ContextMenu = menu;
    }

    private static MenuItem Item(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    private static string FindLabel(Slider slider, object? source)
    {
        if (source is ViewModels.ParamViewModel p)
        {
            return p.Label;
        }

        if (source is ViewModels.EffectParamViewModel ep)
        {
            return ep.Label;
        }

        if (slider.ToolTip is string tip && tip.Length < 60)
        {
            return tip;
        }

        // Beschriftung: der TextBlock direkt vor dem Regler im selben Panel.
        if (slider.Parent is Panel panel)
        {
            var i = panel.Children.IndexOf(slider);
            if (i > 0 && panel.Children[i - 1] is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text))
            {
                var text = tb.Text;
                var colon = text.IndexOf(':', StringComparison.Ordinal);
                return colon > 0 ? text[..colon] : text;
            }
        }

        return BindingOperations.GetBindingExpression(slider, System.Windows.Controls.Primitives.RangeBase.ValueProperty)?.ResolvedSourcePropertyName ?? L.T("Regler");
    }
}
