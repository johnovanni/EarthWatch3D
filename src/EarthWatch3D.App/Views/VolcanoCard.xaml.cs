using System.Windows.Controls;

namespace EarthWatch3D.App.Views;

/// <summary>
/// The Volcanoes layer's card, lower left (above the Temperature card when both show): which report is shown, how old it is,
/// the US alert counts, and what is wrong when a check fails. DataContext: VolcanoCardViewModel.
/// </summary>
public partial class VolcanoCard : UserControl
{
    public VolcanoCard() => InitializeComponent();
}
