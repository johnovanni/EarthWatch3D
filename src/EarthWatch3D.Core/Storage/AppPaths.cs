using GlobeCore.Storage;

namespace EarthWatch3D.Core.Storage;

/// <summary>
/// Folder layout under the app's data root: GlobeCore's <see cref="AppDataRoot"/> (root, cache, logs, settings, download
/// meter) plus EarthWatch3D's own folders (NWS zones, the event cache, the cloud images and the boundary sets).
/// </summary>
public sealed record AppPaths(AppDataRoot Data)
{
    /// <summary>The folder name under %LOCALAPPDATA% (or the package's LocalCache\Local).</summary>
    public const string AppName = "EarthWatch3D";

    public string Root => Data.Root;
    public string CacheDir => Data.CacheDir;
    public string ZonesDir => Path.Combine(CacheDir, "zones");
    public string LogsDir => Data.LogsDir;
    public string SettingsFile => Data.SettingsFile;
    public string EventsFile => Path.Combine(CacheDir, "events.json");
    /// <summary>The volcano store: saved weekly reports and USGS alert snapshots.</summary>
    public string VolcanoesFile => Path.Combine(CacheDir, "volcanoes.json");
    public string CloudsDir => Path.Combine(CacheDir, "clouds");
    /// <summary>Newer Natural Earth boundary sets the "Borders" feed has downloaded and validated, one folder per release tag.</summary>
    public string BoundariesDir => Path.Combine(CacheDir, "boundaries");
    /// <summary>The hourly temperature maps (one NOAA GRIB2 record each) kept for the 7-day replay.</summary>
    public string TemperatureDir => Path.Combine(CacheDir, "temperature");
    /// <summary>The yearly climate maps (one compact file) and when NASA's files were last checked.</summary>
    public string ClimateDir => Path.Combine(CacheDir, "climate");
    public string DownloadMeterFile => Data.DownloadMeterFile;

    public static AppPaths Default => ForUser(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), PackageIdentity.FamilyName);

    /// <summary>
    /// The data root for a user. Packaged (MSIX) apps get Windows' redirected folder named directly, so the
    /// paths the app shows are the real ones; unpackaged apps use <c>%LOCALAPPDATA%\EarthWatch3D</c>.
    /// </summary>
    public static AppPaths ForUser(string localAppData, string? packageFamilyName) =>
        new(AppDataRoot.ForUser(AppName, localAppData, packageFamilyName));

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(CacheDir);
        Directory.CreateDirectory(ZonesDir);
        Directory.CreateDirectory(CloudsDir);
        // The boundary store's folder: the sets the "Borders" feed adopts, and any remembered rejection (rejected.json).
        Directory.CreateDirectory(BoundariesDir);
        Directory.CreateDirectory(TemperatureDir);
        Directory.CreateDirectory(ClimateDir);
        Directory.CreateDirectory(LogsDir);
    }
}
