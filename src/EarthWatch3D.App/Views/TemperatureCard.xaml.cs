using System.Windows.Controls;

namespace EarthWatch3D.App.Views;

/// <summary>
/// The Temperature layer's card, lower left: the choice between Now and Climate, the color legend, what is drawn and for which
/// hour or year (in Climate with the graph of every year), its source, and why a map is missing. DataContext: TemperatureViewModel.
/// </summary>
public partial class TemperatureCard : UserControl
{
    public TemperatureCard() => InitializeComponent();
}
