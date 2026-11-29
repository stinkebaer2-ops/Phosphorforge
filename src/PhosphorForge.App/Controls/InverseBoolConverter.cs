using System.Globalization;
using System.Windows.Data;

namespace PhosphorForge.App.Controls;

/// <summary>Kehrt einen bool um (in beide Richtungen), z. B. für „Mischen“ = nicht „Anschauen“.</summary>
[ValueConversion(typeof(bool), typeof(bool))]
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}
