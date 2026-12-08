using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Goldtech.Desktop;

/// <summary>Marks the navigation entry of the page on screen (see the NavItem style).</summary>
public static class Nav
{
    public static readonly DependencyProperty IsCurrentProperty =
        DependencyProperty.RegisterAttached("IsCurrent", typeof(bool), typeof(Nav), new PropertyMetadata(false));

    public static bool GetIsCurrent(DependencyObject element) => (bool)element.GetValue(IsCurrentProperty);

    public static void SetIsCurrent(DependencyObject element, bool value) => element.SetValue(IsCurrentProperty, value);
}

/// <summary>True when the entry's module (value 0) is the active one (value 1) and the module page is showing (value 2).</summary>
public sealed class CurrentModuleConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [{ } module, var active, true] && ReferenceEquals(module, active);

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
