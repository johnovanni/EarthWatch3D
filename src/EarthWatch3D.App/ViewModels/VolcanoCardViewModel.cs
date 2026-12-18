using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using EarthWatch3D.Core.Volcanoes;

namespace EarthWatch3D.App.ViewModels;

/// <summary>
/// The Volcanoes card's words: which weekly report is shown and how old it is, the US alert counts, and what is wrong when a
/// check fails, each as one line. Worked out again when the store changes (on a feed thread: marshalled), the display time
/// moves or live mode changes, and on every tick, so "no newer report yet" and "alerts unknown" appear without a new fetch.
/// </summary>
public sealed partial class VolcanoCardViewModel : ObservableObject
{
    public const string Title = "Volcanoes";

    /// <summary>More days than this between the report week's end and the display date: no newer report has come.</summary>
    internal const int OldAfterDays = 10;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly string[] Levels = ["Warning", "Watch", "Advisory"];

    private readonly MainViewModel _vm;
    private readonly Dispatcher? _dispatcher;
    private int _storeChangePending;

    /// <param name="dispatcher">The UI thread's dispatcher (the store changes on feed threads); null in tests, where changes apply directly.</param>
    public VolcanoCardViewModel(MainViewModel vm, Dispatcher? dispatcher)
    {
        _vm = vm ?? throw new ArgumentNullException(nameof(vm));
        _dispatcher = dispatcher;
        _lines = Compute();
        _isShown = Shown();
        vm.Volcanoes.Changed += OnStoreChanged;
        vm.Ticked += (_, _) => Refresh();
        vm.DisplayTimeChanged += (_, _) => Refresh();
        vm.Timeline.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TimelineViewModel.IsLive)) Refresh(); };
        vm.Layers.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LayersViewModel.ShowVolcanoes)) Refresh(); };
        vm.Temperature.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TemperatureViewModel.IsClimate)) Refresh(); };
    }

    /// <summary>The card's lines under its title.</summary>
    [ObservableProperty] private IReadOnlyList<string> _lines;

    /// <summary>The layer is on and the Climate view is not open (it hides every live layer).</summary>
    [ObservableProperty] private bool _isShown;

    /// <summary>Works the lines out again (UI thread).</summary>
    public void Refresh()
    {
        IsShown = Shown();
        var lines = Compute();
        if (!lines.SequenceEqual(Lines)) Lines = lines;
    }

    private bool Shown() => _vm.Layers.ShowVolcanoes && !_vm.Temperature.IsClimate;

    private IReadOnlyList<string> Compute() =>
        BuildLines(_vm.Volcanoes.At(_vm.DisplayTimeUtc, _vm.Timeline.IsLive), _vm.DisplayTimeUtc, _vm.NowUtc, _vm.Timeline.IsLive);

    // Called on the feed thread that wrote the store. Only a flag crosses threads.
    private void OnStoreChanged(object? sender, EventArgs e)
    {
        if (_dispatcher is null || _dispatcher.CheckAccess()) { Refresh(); return; }
        if (Interlocked.Exchange(ref _storeChangePending, 1) == 1) return;
        _dispatcher.BeginInvoke(() =>
        {
            Volatile.Write(ref _storeChangePending, 0);
            Refresh();
        });
    }

    /// <summary>The lines for what is shown at <paramref name="displayUtc"/> (times are UTC; "today" is <paramref name="nowUtc"/>'s date).</summary>
    internal static IReadOnlyList<string> BuildLines(VolcanoView v, DateTime displayUtc, DateTime nowUtc, bool live)
    {
        var lines = new List<string>();

        // The report.
        if (v.Week is { } week)
        {
            lines.Add($"Weekly report for {VolcanoText.ReportDates(week.From, week.To)}");
            lines.Add("Smithsonian / USGS");
            if (DateOnly.FromDateTime(displayUtc) > week.To.AddDays(OldAfterDays))
                lines.Add("The Smithsonian's feed has no newer report yet; their website may have one.");
            if (v.ReportCheckFailing)
                lines.Add(v.ReportCheckedUtc is { } ok
                    ? $"Could not check for a newer report since {Time(ok, nowUtc)}. Still trying."
                    : "Could not check for a newer report. Still trying.");
        }
        else if (!live) lines.Add("No volcano report saved from before this time");
        else lines.Add(v.ReportCheckFailing ? "Could not get the volcano report yet. Still trying." : "Loading volcano reports…");

        // The US alerts.
        switch (v.AlertsState)
        {
            case AlertsState.NoneSavedBefore:
                lines.Add("No US alerts saved from before this time");
                break;
            case AlertsState.NotYetChecked:
                if (v.AlertsCheckFailing) lines.Add("Could not check US volcano alerts yet. Still trying.");
                else if (v.Week is not null) lines.Add("Loading US volcano alerts…");   // with no report, the line above already says loading
                break;
            case AlertsState.NotCheckedThen:
                lines.Add(VolcanoText.AlertsNotCheckedThen);
                break;
            case AlertsState.Unknown:
                lines.Add(v.AlertsCheckedUtc is { } at
                    ? $"US volcano alerts unknown: could not check since {at.ToString("d MMM HH:mm", Invariant)} UTC."
                    : "US volcano alerts unknown: could not check.");
                break;
            default:   // Current or Stale
                lines.Add(Counts(v.Alerts));
                if (v.AlertsState == AlertsState.Stale && v.AlertsCheckedUtc is { } asOf)
                    lines.Add(VolcanoText.AlertsAsOf(asOf, nowUtc) + ". Still trying.");
                break;
        }
        return lines;
    }

    // "US alerts: 1 Watch, 2 Advisory" (Warning, Watch, Advisory; none left out), then any other level as sent
    // ("1 other (UNASSIGNED)"); "no US volcano above normal" only when there is no alert at all.
    private static string Counts(IReadOnlyList<UsgsAlert> alerts)
    {
        bool Is(UsgsAlert a, string level) => string.Equals(a.AlertLevel?.Trim(), level, StringComparison.OrdinalIgnoreCase);
        var parts = Levels
            .Select(level => (level, n: alerts.Count(a => Is(a, level))))
            .Where(p => p.n > 0)
            .Select(p => $"{p.n} {p.level}")
            .ToList();
        var other = alerts.Where(a => !Levels.Any(l => Is(a, l))).ToList();
        if (other.Count > 0)
        {
            var named = other.Select(a => a.AlertLevel?.Trim() is { Length: > 0 } l ? l : "no level").Distinct();
            parts.Add($"{other.Count} other ({string.Join(", ", named)})");
        }
        return parts.Count == 0 ? "No US volcano above normal" : "US alerts: " + string.Join(", ", parts);
    }

    // "14:05 UTC", with the day ("3 Dec 14:05 UTC") when it was not today.
    private static string Time(DateTime utc, DateTime nowUtc) =>
        utc.ToString(utc.Date == nowUtc.Date ? "HH:mm" : "d MMM HH:mm", Invariant) + " UTC";
}
