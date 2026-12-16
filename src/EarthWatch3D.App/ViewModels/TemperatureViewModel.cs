using System.Globalization;
using AstroCore.Earth;
using CommunityToolkit.Mvvm.ComponentModel;
using EarthWatch3D.App.Rendering;
using EarthWatch3D.Core.Temperature;
using EarthWatch3D.Core.Temperature.Gfs;
using GlobeCore.Geo;

namespace EarthWatch3D.App.ViewModels;

/// <summary>What the Temperature layer shows: the air temperature at the display time, or each year's difference from average.</summary>
public enum TemperatureView { Now, Climate }

/// <summary>
/// The Temperature layer's state and the card's words. The globe draws <see cref="Map"/> and the card names that map's
/// hour, so the two always agree. <see cref="Controllers.TemperatureController"/> decides which map that is. The Climate
/// view's years are in the other half of the class.
/// </summary>
public partial class TemperatureViewModel : ObservableObject
{
    /// <summary>
    /// The layer is on, whether or not a map has arrived: clouds, the night shading and the day/night line are then not
    /// drawn, and coastlines and borders are dark. Their own settings do not change. Follows the layer strip's button
    /// (<see cref="LayersViewModel.ShowTemperature"/>).
    /// </summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsClimate))] private bool _isOn;

    // Temperature always opens in Now, because Climate hides the live events.
    partial void OnIsOnChanged(bool value) { if (!value) View = TemperatureView.Now; }

    /// <summary>Now whenever the app starts or the layer is switched on; not saved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsClimate)), NotifyPropertyChangedFor(nameof(ShowsNow)), NotifyPropertyChangedFor(nameof(ShowsClimate))]
    [NotifyPropertyChangedFor(nameof(Legend)), NotifyPropertyChangedFor(nameof(SourceText))]
    private TemperatureView _view = TemperatureView.Now;

    partial void OnViewChanged(TemperatureView value) => IsPlayingYears = false;

    /// <summary>The card's Now button. Letting a button go (false) changes nothing: the other one says what is chosen.</summary>
    public bool ShowsNow { get => View == TemperatureView.Now; set { if (value) View = TemperatureView.Now; } }

    /// <summary>The card's Climate button, as <see cref="ShowsNow"/>.</summary>
    public bool ShowsClimate { get => View == TemperatureView.Climate; set { if (value) View = TemperatureView.Climate; } }

    /// <summary>The map drawn on the globe, or null for none. It can be for another hour than the display time's.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Detail))] private TemperatureMap? _map;

    /// <summary>The map for the display time's hour is being read or fetched.</summary>
    [ObservableProperty] private bool _isLoading;

    /// <summary>Why the globe does not show the display time's map, or null when it does.</summary>
    [ObservableProperty] private string? _message;

    /// <summary>The globe shows a year: everything live is hidden, and the year bar takes the time bar's place.</summary>
    public bool IsClimate => IsOn && View == TemperatureView.Climate;

    public string Title => "Temperature";

    public ColorLegend Legend => ShowsClimate ? ColorLegend.Climate : ColorLegend.Now;

    /// <summary>What is drawn, and the hour it is for: always the map's, never the clock's. Empty with no map.</summary>
    public string Detail => Map is { } map
        ? "Air 2 m above ground, " + map.ValidUtc.ToString("d MMM HH:mm", CultureInfo.InvariantCulture) + " UTC"
        : "";

    public string SourceText => ShowsClimate
        ? "NASA GISTEMP v4. Color spreads up to 1,200 km from each station. Air over land and sea ice, surface water over open sea. "
            + "NASA may revise recent months."
        : "NOAA GFS weather model, not thermometer readings";

    /// <summary>The tooltip at a place on the globe, such as "41 °F (5 °C) · 45.0°N 93.3°W".</summary>
    public static string NowReading(double celsius, GeoPosition place) =>
        (double.IsNaN(celsius) ? "No data" : TemperatureText.Reading(celsius)) + " · " + GeoFormat.LatLon(place);
}
