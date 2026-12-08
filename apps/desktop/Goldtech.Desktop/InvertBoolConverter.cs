using System.Globalization;
using System.Windows.Data;

namespace Goldtech.Desktop;

/// <summary>Inverts a bool for IsEnabled bindings (for example, disable a button while an operation runs).</summary>
public sealed class InvertBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is bool b && !b;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is bool b && !b;
}
