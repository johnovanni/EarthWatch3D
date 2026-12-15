using System.Windows.Controls;

namespace EarthWatch3D.App.Views;

/// <summary>
/// The Temperature layer's card, lower left: the color legend, what is drawn and for which hour, its source, and why a
/// map is missing. DataContext: TemperatureViewModel.
/// </summary>
public partial class TemperatureCard : UserControl
{
    public TemperatureCard() => InitializeComponent();
}
