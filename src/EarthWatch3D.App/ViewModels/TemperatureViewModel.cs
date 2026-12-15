using CommunityToolkit.Mvvm.ComponentModel;

namespace EarthWatch3D.App.ViewModels;

/// <summary>The Temperature layer's state.</summary>
public partial class TemperatureViewModel : ObservableObject
{
    /// <summary>
    /// The layer is on, whether or not a map has arrived: clouds, the night shading and the day/night line are then not
    /// drawn, and coastlines and borders are dark. Their own settings do not change.
    /// </summary>
    [ObservableProperty] private bool _isOn;
}
