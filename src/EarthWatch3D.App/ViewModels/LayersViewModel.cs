using CommunityToolkit.Mvvm.ComponentModel;
using EarthWatch3D.Core.Storage;
using GlobeCore.Regions;
using GlobeCore.Storage;

namespace EarthWatch3D.App.ViewModels;

/// <summary>The layer strip's toggles. Starts from the saved settings; any change is saved.</summary>
public partial class LayersViewModel : ObservableObject
{
    private readonly ISettingsStore<AppSettings> _store;

    [ObservableProperty] private bool _showQuakes;
    [ObservableProperty] private bool _showCyclones;
    [ObservableProperty] private bool _showAlerts;
    [ObservableProperty] private bool _showEonet;
    /// <summary>The "Boundaries" layer: coastlines and country borders (the setting keeps its first name, ShowCoastlines).</summary>
    [ObservableProperty] private bool _showCoastlines;
    [ObservableProperty] private bool _showPlates;
    [ObservableProperty] private bool _showLightning;
    [ObservableProperty] private bool _showClouds;
    /// <summary>The Temperature layer's switch; <see cref="TemperatureViewModel.IsOn"/> follows it.</summary>
    [ObservableProperty] private bool _showTemperature;
    /// <summary>The Volcanoes layer: the newest weekly report's erupting volcanoes and the US volcano alerts.</summary>
    [ObservableProperty] private bool _showVolcanoes;
    /// <summary>The clouds legend's line saying which day the image is from; set by the scene.</summary>
    [ObservableProperty] private string _cloudsLegend = "No image yet.";
    /// <summary>
    /// The Boundaries legend's line naming the boundary edition drawn and the rules applied (ruling B-6); set by the scene
    /// once the borders are drawn and again after each update (<see cref="BoundariesLegendFor"/>).
    /// </summary>
    [ObservableProperty] private string _boundariesLegend = "Borders: loading.";
    /// <summary>The lightning legend's per-sensor lines; refreshed by the scene every second.</summary>
    [ObservableProperty] private string _lightningLegend = "";
    /// <summary>The Volcanoes legend's line naming the weekly report shown; set by the layer.</summary>
    [ObservableProperty] private string _volcanoesLegend = "No weekly report yet.";
    /// <summary>The strip shows text labels beside its icons.</summary>
    [ObservableProperty] private bool _isExpanded;

    public LayersViewModel(ISettingsStore<AppSettings> store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        var s = store.Load();
        _showQuakes = s.ShowQuakes;
        _showCyclones = s.ShowCyclones;
        _showAlerts = s.ShowAlerts;
        _showEonet = s.ShowEonet;
        _showCoastlines = s.ShowCoastlines;
        _showPlates = s.ShowPlates;
        _showLightning = s.ShowLightning;
        _showClouds = s.ShowClouds;
        _showTemperature = s.ShowTemperature;
        _showVolcanoes = s.ShowVolcanoes;
        _isExpanded = s.LayerStripExpanded;
    }

    /// <summary>"Borders: Natural Earth 5.1.2 (2022-05-13); Crimea shown as part of Ukraine (UN General Assembly resolution 68/262)".</summary>
    public static string BoundariesLegendFor(BoundarySet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        return "Borders: " + set.Describe();
    }

    partial void OnShowQuakesChanged(bool value) => Save("quakes");
    partial void OnShowCyclonesChanged(bool value) => Save("cyclones");
    partial void OnShowAlertsChanged(bool value) => Save("alerts");
    partial void OnShowEonetChanged(bool value) => Save("eonet");
    partial void OnShowCoastlinesChanged(bool value) => Save("coastlines");
    partial void OnShowPlatesChanged(bool value) => Save("plates");
    partial void OnShowLightningChanged(bool value) => Save("lightning");
    partial void OnShowCloudsChanged(bool value) => Save("clouds");
    partial void OnShowTemperatureChanged(bool value) => Save("temperature");
    partial void OnShowVolcanoesChanged(bool value) => Save("volcanoes");
    partial void OnIsExpandedChanged(bool value) => Save(null);

    // Layers turned on for this run only (--layers) and the saved value each must keep until the user toggles it.
    private readonly Dictionary<string, bool> _transient = [];
    private bool _applying;

    /// <summary>
    /// Switches the named layers on for this run only (the <c>--layers</c> diagnostic): their saved values are kept, so nothing
    /// persists unless the user toggles that layer. Names: quakes, cyclones, alerts, eonet, volcanoes, coastlines, plates, lightning,
    /// clouds, temperature
    /// (as <see cref="Diagnostics.LaunchOptions.CanonicalLayer"/> gives them: --layers boundaries arrives here as coastlines).
    /// </summary>
    public void TurnOnForThisRun(IEnumerable<string> names)
    {
        _applying = true;
        try
        {
            foreach (var n in names.Select(x => x.ToLowerInvariant()))
            {
                bool? saved = n switch
                {
                    "quakes" => ShowQuakes, "cyclones" => ShowCyclones, "alerts" => ShowAlerts,
                    "eonet" => ShowEonet, "coastlines" => ShowCoastlines, "plates" => ShowPlates, "lightning" => ShowLightning,
                    "clouds" => ShowClouds, "temperature" => ShowTemperature, "volcanoes" => ShowVolcanoes, _ => null,
                };
                if (saved is null) continue;
                _transient.TryAdd(n, saved.Value);
                switch (n)
                {
                    case "quakes": ShowQuakes = true; break;
                    case "cyclones": ShowCyclones = true; break;
                    case "alerts": ShowAlerts = true; break;
                    case "eonet": ShowEonet = true; break;
                    case "coastlines": ShowCoastlines = true; break;
                    case "plates": ShowPlates = true; break;
                    case "lightning": ShowLightning = true; break;
                    case "clouds": ShowClouds = true; break;
                    case "temperature": ShowTemperature = true; break;
                    case "volcanoes": ShowVolcanoes = true; break;
                }
            }
        }
        finally { _applying = false; }
    }

    private void Save(string? changed)
    {
        if (_applying) return;
        if (changed is not null) _transient.Remove(changed);
        bool P(string n, bool current) => _transient.TryGetValue(n, out var saved) ? saved : current;
        _store.Save(_store.Load() with
        {
            ShowQuakes = P("quakes", ShowQuakes),
            ShowCyclones = P("cyclones", ShowCyclones),
            ShowAlerts = P("alerts", ShowAlerts),
            ShowEonet = P("eonet", ShowEonet),
            ShowCoastlines = P("coastlines", ShowCoastlines),
            ShowPlates = P("plates", ShowPlates),
            ShowLightning = P("lightning", ShowLightning),
            ShowClouds = P("clouds", ShowClouds),
            ShowTemperature = P("temperature", ShowTemperature),
            ShowVolcanoes = P("volcanoes", ShowVolcanoes),
            LayerStripExpanded = IsExpanded,
        });
    }
}
