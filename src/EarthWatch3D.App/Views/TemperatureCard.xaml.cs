using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace EarthWatch3D.App.Views;

/// <summary>
/// The Temperature layer's card, lower left: the color legend, what is drawn and for which hour, its source, and why a
/// map is missing. DataContext: TemperatureViewModel.
/// </summary>
public partial class TemperatureCard : UserControl
{
    public TemperatureCard() => InitializeComponent();
}

/// <summary>A null or empty text takes no room.</summary>
public sealed class EmptyToCollapsedConverter : IValueConverter
{
    public static readonly EmptyToCollapsedConverter Instance = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
