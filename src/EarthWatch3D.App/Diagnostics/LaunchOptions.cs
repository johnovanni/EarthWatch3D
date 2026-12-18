using System.Globalization;
using System.IO;
using AstroCore.Earth;

namespace EarthWatch3D.App.Diagnostics;

/// <summary>
/// Diagnostic command-line options (see README, "Diagnostics"):
/// <c>--snapshot &lt;png path&gt;</c> saves a picture of the window once the globe is shown, then exits;
/// <c>--face-sun</c> turns the camera to the Sun first; <c>--delay-ms N</c> waits N ms before the picture (default 1500);
/// <c>--snapshot-recompose</c> (with <c>--snapshot</c>) saves two pictures, <c>-a</c> and <c>-b</c>, the second after the
/// app's clock is moved 6 hours ahead and the globe recomposed;
/// <c>--offline-samples &lt;dir&gt;</c> answers every feed request from the sample files in the folder, with a temporary
/// cache and settings; <c>--display-time &lt;ISO UTC&gt;</c> starts in replay at that time;
/// <c>--look-at &lt;lat,lon&gt;</c> turns the camera to that point once the globe is shown;
/// <c>--layers &lt;list&gt;</c> switches the named layers on for this run only, without saving (comma list of
/// quakes, cyclones, alerts, eonet, volcanoes, coastlines, plates, lightning, clouds, temperature; for example <c>--layers plates</c>; <c>boundaries</c>,
/// the name on the layer's button, is the same as <c>coastlines</c>).
/// <c>--climate-year &lt;year&gt;</c> turns Temperature on in its Climate view at that year (1880 up to this year), for this run only
/// and without saving; if the record has no map for the year, the nearest year it has is shown (and logged);
/// <c>--dialog about|welcome</c> opens that dialog once the globe is shown; with <c>--snapshot</c> the picture is of the
/// dialog alone (not the main window).
/// <c>--snapshot-scenes &lt;json&gt; --snapshot-out &lt;dir&gt;</c> (with <c>--offline-samples</c>) takes one picture per scene in
/// the JSON file, each with its own display time, camera and layers, saved as <c>&lt;dir&gt;\&lt;name&gt;.png</c>, in one launch.
/// Unknown arguments are ignored. The older options (snapshot, delay) also ignore a missing or bad value; the newer
/// ones report it in <see cref="Error"/>, one line per problem.
/// </summary>
public sealed record LaunchOptions(string? SnapshotPath, bool FaceSun, int DelayMs, bool SnapshotRecompose = false,
                                   string? OfflineSamplesDir = null, DateTime? DisplayTimeUtc = null,
                                   GeoPosition? LookAt = null, string? Error = null,
                                   IReadOnlyList<string>? Layers = null, string? Dialog = null, bool Bench = false,
                                   string? SnapshotScenesFile = null, string? SnapshotOutDir = null, int? ClimateYear = null)
{
    public const int DefaultDelayMs = 1500;
    /// <summary>The first year of NASA's record, and so of <c>--climate-year</c>.</summary>
    public const int FirstClimateYear = 1880;
    public static readonly string[] LayerNames = ["quakes", "cyclones", "alerts", "eonet", "volcanoes", "coastlines", "plates", "lightning", "clouds", "temperature"];

    /// <summary>
    /// Other names a layer is known by: the coastlines layer's button reads "Boundaries" (EW-002), while the saved setting
    /// (<c>ShowCoastlines</c>) and the name <c>coastlines</c> stay as they were, so existing commands and scenes keep working.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> LayerAliases = new Dictionary<string, string> { ["boundaries"] = "coastlines" };

    /// <summary>The help text listing the layer names, with the aliases.</summary>
    public static string LayerNamesText =>
        string.Join(", ", LayerNames) + string.Concat(LayerAliases.Select(a => $" ({a.Key} is the same as {a.Value})"));

    /// <summary>The layer's name in <see cref="LayerNames"/> (any case, or an alias), or null if it is not a layer.</summary>
    public static string? CanonicalLayer(string name)
    {
        var n = (name ?? "").Trim().ToLowerInvariant();
        if (LayerAliases.TryGetValue(n, out var real)) return real;
        return LayerNames.Contains(n) ? n : null;
    }
    public static readonly string[] DialogNames = ["about", "welcome"];
    public const string DisplayTimeExample = "2026-11-11T20:00:00Z";

    private static readonly string[] UtcFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
        "yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mmzzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz",
    ];

    /// <summary>True when <see cref="Diagnostics.SnapshotDiagnostic"/> has something to do after the first compose.</summary>
    public bool Any => SnapshotPath != null || SnapshotScenesFile != null || FaceSun || LookAt != null || Dialog != null;

    /// <summary>
    /// True for any run that is not a normal user session: a picture, a camera move, offline samples, a dialog or the
    /// benchmark. Such runs must never open a modal window of their own (the Welcome would hang a --snapshot run).
    /// </summary>
    public bool IsDiagnosticRun => Any || OfflineSamplesDir != null || Bench;

    public static LaunchOptions Parse(IReadOnlyList<string> args)
    {
        string? snapshot = null, offline = null;
        bool faceSun = false, recompose = false;
        int delay = DefaultDelayMs;
        DateTime? displayTime = null;
        GeoPosition? lookAt = null;
        List<string>? layers = null;
        string? dialog = null;
        bool bench = false;
        string? scenesFile = null, scenesOut = null;
        int? climateYear = null;
        var errors = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--snapshot" when i + 1 < args.Count:
                    snapshot = args[++i];
                    break;
                case "--face-sun":
                    faceSun = true;
                    break;
                case "--bench":
                    bench = true;   // PerfRun (PERF_LOG builds) reads it from the raw arguments itself
                    break;
                case "--bench-lightning" when i + 1 < args.Count
                                              && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out _):
                    bench = true;   // PerfRun reads the count itself; a count alone is a benchmark run too
                    i++;
                    break;
                case "--snapshot-recompose":
                    recompose = true;
                    break;
                case "--delay-ms" when i + 1 < args.Count
                                       && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int ms):
                    delay = ms;
                    i++;
                    break;
                case "--offline-samples":
                    if (Value(args, ref i, errors, "a folder of sample files, such as tests\\Samples") is { } dir) offline = dir;
                    break;
                case "--display-time":
                    if (Value(args, ref i, errors, "a UTC time such as " + DisplayTimeExample) is not { } t) break;
                    if (TryParseUtc(t, out var utc)) displayTime = utc;
                    else errors.Add($"--display-time: '{t}' is not a UTC date and time. Use the ISO form, for example {DisplayTimeExample}.");
                    break;
                case "--look-at":
                    if (Value(args, ref i, errors, "a latitude and longitude such as 10,-165") is not { } p) break;
                    if (TryParseLatLon(p, out var pos)) lookAt = pos;
                    else errors.Add($"--look-at: '{p}' is not a latitude,longitude pair in degrees (latitude −90 to 90, longitude −180 to 180, east positive), for example 10,-165.");
                    break;
                case "--dialog":
                    if (Value(args, ref i, errors, "one of " + string.Join(", ", DialogNames)) is not { } d) break;
                    if (DialogNames.Contains(d.ToLowerInvariant())) dialog = d.ToLowerInvariant();
                    else errors.Add($"--dialog: '{d}' is not a dialog. Use one of {string.Join(", ", DialogNames)}.");
                    break;
                case "--snapshot-scenes":
                    if (Value(args, ref i, errors, "a scenes JSON file, such as tests\\SnapshotScenes\\scenes.json") is { } sf) scenesFile = sf;
                    break;
                case "--snapshot-out":
                    if (Value(args, ref i, errors, "a folder for the pictures") is { } so) scenesOut = so;
                    break;
                case "--climate-year":
                    int thisYear = DateTime.UtcNow.Year;
                    if (Value(args, ref i, errors, $"a year from {FirstClimateYear} to {thisYear}") is not { } y) break;
                    if (int.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out int year) && year >= FirstClimateYear && year <= thisYear)
                        climateYear = year;
                    else errors.Add($"--climate-year: '{y}' is not a year from {FirstClimateYear} to {thisYear}, for example 2025.");
                    break;
                case "--layers":
                    if (Value(args, ref i, errors, "a comma list such as plates, from " + LayerNamesText) is not { } list) break;
                    var given = list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    var bad = given.Where(n => CanonicalLayer(n) is null).ToList();
                    if (given.Length == 0 || bad.Count > 0)
                        errors.Add($"--layers: '{(bad.Count > 0 ? string.Join(", ", bad) : list)}' is not a layer. Use any of {LayerNamesText}.");
                    else layers = given.Select(n => CanonicalLayer(n)!).Distinct().ToList();
                    break;
            }
        }
        if ((scenesFile is null) != (scenesOut is null) && errors.Count == 0)
            errors.Add("--snapshot-scenes and --snapshot-out go together: give both, or neither.");
        return new LaunchOptions(snapshot, faceSun, delay, recompose, offline, displayTime, lookAt,
                                 errors.Count == 0 ? null : string.Join(Environment.NewLine, errors), layers, dialog, bench, scenesFile, scenesOut, climateYear);
    }

    private static string? Value(IReadOnlyList<string> args, ref int i, List<string> errors, string what)
    {
        if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) return args[++i];
        errors.Add($"{args[i]} needs a value: {what}.");
        return null;
    }

    /// <summary>ISO 8601 with a 'Z' or an offset (a time without a zone is refused rather than guessed), as UTC.</summary>
    public static bool TryParseUtc(string text, out DateTime utc)
    {
        if (DateTimeOffset.TryParseExact(text.Trim(), UtcFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var dto))
        {
            utc = dto.UtcDateTime;
            return true;
        }
        utc = default;
        return false;
    }

    private static bool TryParseLatLon(string text, out GeoPosition position)
    {
        position = default;
        var parts = text.Split(',');
        if (parts.Length != 2
            || !double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double lat)
            || !double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double lon)
            || !(Math.Abs(lat) <= 90) || !(Math.Abs(lon) <= 180)) return false;
        position = new GeoPosition(lat, lon);
        return true;
    }

    /// <summary>Inserts "-<paramref name="suffix"/>" before the extension: earth.png → earth-a.png.</summary>
    public static string WithSuffix(string path, string suffix) =>
        Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + "-" + suffix + Path.GetExtension(path));
}
