using System.Windows.Markup;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.Localization;

/// <summary>
/// XAML: <c>{l:Tr 'Speichern'}</c> liefert den Text in der eingestellten Sprache. Die Sprache steht beim
/// Laden der Oberfläche fest, deshalb genügt ein einmaliger Wert (keine Bindung).
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string text) => Text = text;

    [ConstructorArgument("text")]
    public string Text { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}
