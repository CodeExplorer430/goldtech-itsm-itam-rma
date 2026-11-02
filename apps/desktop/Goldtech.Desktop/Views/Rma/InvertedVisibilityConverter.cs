using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Goldtech.Desktop.Views.Rma;

/// <summary>True collapses, false shows. Used for "nothing open yet" placeholders.</summary>
public sealed class InvertedVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
