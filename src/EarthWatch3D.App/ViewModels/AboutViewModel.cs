using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EarthWatch3D.App.Rendering;
using EarthWatch3D.App.Services;
using EarthWatch3D.Core.Volcanoes;
using EarthWatch3D.Core;
using GlobeCore.Wpf.Services;

namespace EarthWatch3D.App.ViewModels;

/// <summary>One line of the About window's lists: a name that links to <paramref name="Url"/>, and what it is credited for.</summary>
public sealed record Credit(string Name, string Text, string Url);

/// <summary>The About window: version, every data credit, the libraries' licences, the data folder.</summary>
public sealed partial class AboutViewModel : ObservableObject
{
    public const string NoticesFileName = "THIRD-PARTY-NOTICES.txt";

    public const string GistempUrl = "https://data.giss.nasa.gov/gistemp/";

    private readonly ILinkOpener _opener;
    private readonly bool _mtgAvailable;

    /// <param name="climateDownloadedUtc">
    /// When the saved climate record was downloaded, or null if none is saved. It reads a file, so it is called once, on a pool
    /// thread, and the NASA credit says "accessed" with that date once it has answered (the window does not wait for it).
    /// Null itself (or a failure) leaves the date out.
    /// </param>
    public AboutViewModel(ILinkOpener opener, string dataFolder, bool mtgAvailable = LightningLayer.MtgAvailable,
                          Func<DateTime?>? climateDownloadedUtc = null)
    {
        _opener = opener ?? throw new ArgumentNullException(nameof(opener));
        DataFolder = dataFolder;
        _mtgAvailable = mtgAvailable;
        _credits = BuildCredits(mtgAvailable, null);
        ClimateDateLoaded = climateDownloadedUtc is null ? Task.CompletedTask : LoadClimateDateAsync(climateDownloadedUtc);
    }

    public string Version { get; } = "Version " + AppInfo.Version;

    /// <summary>The data credits. Replaced (and announced) once the date of the saved NASA download is known.</summary>
    public IReadOnlyList<Credit> Credits { get => _credits; private set => SetProperty(ref _credits, value); }
    private IReadOnlyList<Credit> _credits;

    /// <summary>Completes when the date of the saved NASA download has been read and the credits show it (or it is known to be none).</summary>
    internal Task ClimateDateLoaded { get; }

    public IReadOnlyList<Credit> Licences { get; } =
    [
        new("HelixToolkit.Wpf", "MIT licence", "http://www.helix-toolkit.org/"),
        new("CommunityToolkit.Mvvm", "MIT licence", "https://github.com/CommunityToolkit/dotnet"),
        new("PureHDF", "MIT licence", "https://apollo3zehn.github.io/PureHDF/"),
        new("WPF", "MIT licence", "https://github.com/dotnet/wpf"),
        new(".NET", "MIT licence", "https://github.com/dotnet/runtime"),
    ];

    public string DataFolder { get; }

    /// <summary>Why the last link, folder or file could not be opened; null otherwise.</summary>
    [ObservableProperty] private string? _message;

    [RelayCommand]
    private void OpenLink(string? url)
    {
        if (!string.IsNullOrEmpty(url)) TryOpen(url);
    }

    [RelayCommand]
    private void OpenDataFolder() => TryOpen(DataFolder);

    [RelayCommand]
    private void OpenNotices() => TryOpen(Path.Combine(AppContext.BaseDirectory, NoticesFileName));

    // The target stays in the message so the user can copy it into a browser.
    private void TryOpen(string target)
    {
        try
        {
            _opener.Open(target);
            Message = null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Message = $"Could not open {target}: {ex.Message}";
        }
    }

    private Task LoadClimateDateAsync(Func<DateTime?> read)
    {
        // Back on the thread that made the window, so the list changes where the window can see it.
        var context = SynchronizationContext.Current;
        var done = new TaskCompletionSource();
        void Show(DateTime? when)
        {
            try { if (when is not null) Credits = BuildCredits(_mtgAvailable, when); }
            finally { done.TrySetResult(); }
        }
        _ = Task.Run(() =>
        {
            DateTime? when = null;
            try { when = read(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }   // no date, no "accessed"
            if (context is null) Show(when);
            else context.Post(_ => Show(when), null);
        });
        return done.Task;
    }

    /// <summary>
    /// NASA's own wording for citing GISTEMP: the team's year is the year of the download, and "accessed" is that date. With no
    /// saved download there is neither a date nor a download year, so it is this year's and the date is left out.
    /// </summary>
    internal static string GistempCitation(DateTime? downloadedUtc, int thisYear)
    {
        var accessed = downloadedUtc is { } d
            ? $"Dataset accessed {d.ToUniversalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} at "
            : "";
        var year = downloadedUtc?.ToUniversalTime().Year ?? thisYear;
        return string.Create(CultureInfo.InvariantCulture,
            $"GISTEMP Team, {year}: GISS Surface Temperature Analysis (GISTEMP), version 4. NASA Goddard Institute for Space Studies. {accessed}{GistempUrl}.");
    }

    private static IReadOnlyList<Credit> BuildCredits(bool mtgAvailable, DateTime? climateDownloadedUtc)
    {
        var list = new List<Credit>
        {
            new("USGS", "Earthquakes: U.S. Geological Survey real-time feeds", "https://earthquake.usgs.gov/earthquakes/feed/"),
            new("NOAA National Hurricane Center", "Tropical cyclones (Atlantic and East/Central Pacific)", "https://www.nhc.noaa.gov/"),
            new("GDACS", "Tropical cyclones worldwide: Global Disaster Alert and Coordination System (European Commission and United Nations)", "https://www.gdacs.org/"),
            new("NOAA National Weather Service", "US weather alerts and forecast zones", "https://www.weather.gov/"),
            new("NASA EONET", "Severe storms: Earth Observatory Natural Event Tracker", "https://eonet.gsfc.nasa.gov/"),
            new("NOAA GOES GLM", "Lightning: GOES-19 and GOES-18 Geostationary Lightning Mapper, NOAA", "https://registry.opendata.aws/noaa-goes/"),
        };
        if (mtgAvailable)
            list.Add(new("EUMETSAT", "Lightning over Europe and Africa: Contains EUMETSAT data", "https://www.eumetsat.int/"));
        list.AddRange(
        [
            new("NASA GIBS", "Clouds: VIIRS NOAA-21 true colour, NASA Global Imagery Browse Services", "https://www.earthdata.nasa.gov/engage/open-data-services-software/earthdata-developer-portal/gibs-api"),
            new("NOAA GFS", "Air temperature: NOAA/NCEP Global Forecast System (GFS)", "https://registry.opendata.aws/noaa-gfs-bdp-pds/"),
            new("NASA GISTEMP", GistempCitation(climateDownloadedUtc, DateTime.UtcNow.Year), GistempUrl),
            new("GISTEMP uncertainty", "Lenssen, N., et al., 2024: A GISTEMPv4 observational uncertainty ensemble. J. Geophys. Res. Atmos., 129(17), e2023JD040179, doi:10.1029/2023JD040179",
                "https://doi.org/10.1029/2023JD040179"),
            new("Smithsonian / USGS", "Weekly Volcanic Activity Report, Smithsonian Institution and US Geological Survey", "https://volcano.si.edu/reports_weekly.cfm"),
            new("USGS Volcano Hazards", "Volcano alerts: US Geological Survey Volcano Hazards Program (public domain)", "https://www.usgs.gov/programs/VHP"),
            new("Global Volcanism Program", VolcanoList.Bundled.Citation, "https://volcano.si.edu/"),
            new("NASA Blue Marble", "Globe imagery: NASA Earth Observatory, Blue Marble Next Generation (R. Stöckli, 2004)", "https://science.nasa.gov/earth/earth-observatory/blue-marble-next-generation/"),
            new("Natural Earth", "Coastlines and borders (public domain)", "https://www.naturalearthdata.com/"),
            new("Plate boundaries", "Peter Bird (2003), PB2002; GIS conversion by Hugo Ahlenius, Nordpil. ODC-By 1.0", "https://github.com/fraxen/tectonicplates"),
        ]);
        return list;
    }
}
