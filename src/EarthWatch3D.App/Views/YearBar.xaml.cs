using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace EarthWatch3D.App.Views;

/// <summary>
/// The years since 1880: steps, Play, the slider and the year shown, in the time bar's place while the Climate view is open.
/// DataContext: TemperatureViewModel.
/// </summary>
public partial class YearBar : UserControl
{
    public YearBar() => InitializeComponent();
}

/// <summary>True -> collapsed, anything else -> visible: what makes room for the Climate view.</summary>
public sealed class TrueToCollapsedConverter : IValueConverter
{
    public static readonly TrueToCollapsedConverter Instance = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
