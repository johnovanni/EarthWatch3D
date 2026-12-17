using System.Text.Json;
using System.Text.Json.Serialization;
using EarthWatch3D.Core.Events;
using GlobeCore.Logging;
using GlobeCore.Storage;
using GlobeCore.Time;

namespace EarthWatch3D.Core.Volcanoes;

/// <summary>
/// Keeps the weekly reports (56 days, and always the newest week however old) and the USGS alert snapshots (8 days, plus
/// the newest older one as the baseline), saves them to its own file, and answers "what is shown at this display time".
/// Thread-safe like <see cref="EventStore"/>: writers serialize on one lock, readers read an immutable state.
/// </summary>
/// <remarks>
/// Weeks are ordered by the week's end, then by publication time, so an older week sent again never takes the newest's
/// place. A snapshot keeps the time of its last successful check (<c>ConfirmedUtc</c>): a replay more than
/// <see cref="AlertsConfirmedFor"/> after it, before the next snapshot, did not check the alerts then (the app was not
/// running, or could not reach USGS), and shows none. An identical check after such a gap starts a new snapshot, so the gap
/// stays visible.
/// </remarks>
public sealed class VolcanoStore(IClock clock, VolcanoList list, string? file, IAppLog log)
{
    public static readonly TimeSpan AlertsStaleAfter = TimeSpan.FromHours(24);

    /// <summary>How long after a successful check a replay still trusts it (the alerts are checked every 30 minutes).</summary>
    public static readonly TimeSpan AlertsConfirmedFor = TimeSpan.FromHours(1);
    private static readonly TimeSpan ReportRetention = TimeSpan.FromDays(56);
    private static readonly TimeSpan SnapshotRetention = TimeSpan.FromDays(8);
    private const int FileVersion = 1;

    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() }, WriteIndented = false };

    /// <param name="ConfirmedUtc">The last successful check that found these alerts (the first is <paramref name="AtUtc"/>).</param>
    private sealed record AlertSnapshot(DateTime AtUtc, IReadOnlyList<UsgsAlert> Alerts, DateTime ConfirmedUtc);

    private sealed record State(IReadOnlyList<WeeklyReport> Reports, IReadOnlyList<AlertSnapshot> Snapshots,
        DateTime? ReportCheckedUtc, bool ReportFailing, DateTime? AlertsCheckedUtc, bool AlertsFailing)
    {
        public static readonly State Empty = new([], [], null, false, null, false);
    }

    private sealed record SavedFile(int Version, DateTime? ReportCheckedUtc, DateTime? AlertsCheckedUtc,
        List<WeeklyReport> Reports, List<SavedSnapshot> Snapshots);

    /// <param name="ConfirmedUtc">Null in files written before it was kept: then <paramref name="AtUtc"/>.</param>
    private sealed record SavedSnapshot(DateTime AtUtc, List<UsgsAlert> Alerts, DateTime? ConfirmedUtc = null);

    private readonly object _gate = new();
    private volatile State _state = State.Empty;

    public event EventHandler? Changed;

    /// <summary>Saved report weeks (for tests and diagnostics).</summary>
    public int ReportCount => _state.Reports.Count;

    /// <summary>Saved alert snapshots (for tests and diagnostics).</summary>
    public int SnapshotCount => _state.Snapshots.Count;

    /// <summary>Reads the file if there is one. A missing file starts empty; a damaged one starts empty with a warning.</summary>
    public void Load()
    {
        if (file is null || !File.Exists(file)) return;
        State? loaded = null;
        try
        {
            var saved = JsonSerializer.Deserialize<SavedFile>(File.ReadAllText(file), Json);
            if (saved is null || saved.Version != FileVersion)
                log.Warn($"Volcano file {Path.GetFileName(file)} has an unknown layout; starting empty");
            else if (Problem(saved) is { } problem)
                log.Warn($"Volcano file {Path.GetFileName(file)} is damaged ({problem}); starting empty");
            else
                loaded = new State(Ordered(saved.Reports),
                    [.. saved.Snapshots.OrderBy(s => s.AtUtc).Select(s => new AlertSnapshot(s.AtUtc, s.Alerts, Later(s.ConfirmedUtc, s.AtUtc)))],
                    saved.ReportCheckedUtc, false, saved.AlertsCheckedUtc, false);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            log.Warn($"Volcano file {Path.GetFileName(file)} could not be read; starting empty", e);
        }
        Write(_ => loaded ?? State.Empty, save: false);
    }

    // JSON can hold nulls the types forbid, so check every record before trusting the file.
    private static string? Problem(SavedFile f)
    {
        if (f.Reports is null || f.Snapshots is null) return "missing lists";
        foreach (var r in f.Reports)
        {
            if (r is null) return "null report";
            if (r.Items is null) return "report without items";
            foreach (var i in r.Items)
                if (i is null) return "null report item";
                else if (i.Name is null || i.Country is null || i.Title is null || i.Summary is null) return $"report item {i.Vnum} has a missing text";
        }
        foreach (var sn in f.Snapshots)
        {
            if (sn is null) return "null snapshot";
            if (sn.Alerts is null) return "snapshot without alerts";
            foreach (var a in sn.Alerts)
                if (a is null) return "null alert";
                else if (a.Name is null || a.AlertLevel is null || a.ColorCode is null) return $"alert {a.Vnum} has a missing text";
        }
        return null;
    }

    public void AddReport(WeeklyReport r)
    {
        if (r.Items.Count == 0)
        {
            log.Warn("Volcano report has no volcanoes; kept the saved one");
            return;
        }
        foreach (var i in r.Items.Where(i => list.Find(i.Vnum) is null && i.Position is null))
            log.Warn($"Volcano {i.Vnum} ({i.Name}) has no position in the list or the report; not drawn");
        Write(s =>
        {
            var all = Ordered(s.Reports.Where(x => !(x.From == r.From && x.To == r.To)).Append(r));
            // Never the newest week: the feed can serve the same old week for months, and it must stay shown.
            var cutoff = clock.UtcNow - ReportRetention;
            List<WeeklyReport> reports = [.. all.Where((x, i) => i == all.Count - 1 || x.PublishedUtc >= cutoff)];
            return s with { Reports = reports, ReportCheckedUtc = clock.UtcNow, ReportFailing = false };
        }, save: true);
    }

    private static List<WeeklyReport> Ordered(IEnumerable<WeeklyReport> reports) =>
        [.. reports.OrderBy(x => x.To).ThenBy(x => x.PublishedUtc)];

    private static DateTime Later(DateTime? a, DateTime b) => a is { } t && t > b ? t : b;

    /// <summary>
    /// A successful USGS check at the clock's time. The newest snapshot is confirmed when the alerts are the same and it was
    /// confirmed within <see cref="AlertsConfirmedFor"/>; otherwise a new snapshot is saved.
    /// </summary>
    public void AddAlerts(IReadOnlyList<UsgsAlert> alerts)
    {
        foreach (var a in alerts.Where(a => list.Find(a.Vnum) is null))
            log.Warn($"USGS alert for volcano {a.Vnum} ({a.Name}) is not in the volcano list; not drawn");
        Write(s =>
        {
            var now = clock.UtcNow;
            var snaps = s.Snapshots;
            if (snaps.Count > 0 && SameAlerts(snaps[^1].Alerts, alerts) && now - snaps[^1].ConfirmedUtc <= AlertsConfirmedFor)
                snaps = [.. snaps.Take(snaps.Count - 1), snaps[^1] with { ConfirmedUtc = Later(now, snaps[^1].ConfirmedUtc) }];
            else
                snaps = [.. snaps, new AlertSnapshot(now, [.. alerts], now)];
            var cutoff = now - SnapshotRetention;
            var baseline = snaps.LastOrDefault(x => x.AtUtc < cutoff);
            snaps = [.. snaps.Where(x => x.AtUtc >= cutoff || x == baseline)];
            return s with { Snapshots = snaps, AlertsCheckedUtc = now, AlertsFailing = false };
        }, save: true);
    }

    public void ReportCheckFailed() => Write(s => s with { ReportFailing = true }, save: false);

    public void AlertsCheckFailed() => Write(s => s with { AlertsFailing = true }, save: false);

    private static bool SameAlerts(IReadOnlyList<UsgsAlert> a, IReadOnlyList<UsgsAlert> b)
    {
        static List<(int, string, string, DateTime)> Key(IReadOnlyList<UsgsAlert> x) =>
            [.. x.Select(i => (i.Vnum, i.AlertLevel, i.ColorCode, i.NoticeSentUtc)).Order()];
        return Key(a).SequenceEqual(Key(b));
    }

    /// <summary>
    /// What to show at <paramref name="displayUtc"/>. Live views also say whether the checks are failing or the alerts
    /// too old to trust; a replay shows the report in force then, and the alerts in force then if they were checked within
    /// <see cref="AlertsConfirmedFor"/> before (otherwise <see cref="AlertsState.NotCheckedThen"/>, with none).
    /// </summary>
    public VolcanoView At(DateTime displayUtc, bool live)
    {
        var s = _state;
        // Live always shows the newest data: the display time ticks only now and then, and the PC clock may differ from the feed's.
        var week = live ? s.Reports.LastOrDefault() : s.Reports.LastOrDefault(r => r.PublishedUtc <= displayUtc);
        var snap = live ? s.Snapshots.LastOrDefault() : s.Snapshots.LastOrDefault(x => x.AtUtc <= displayUtc);

        AlertsState state;
        if (live)
        {
            state = s.AlertsCheckedUtc is not { } ok ? AlertsState.NotYetChecked
                : clock.UtcNow - ok > AlertsStaleAfter ? AlertsState.Unknown
                : s.AlertsFailing ? AlertsState.Stale : AlertsState.Current;
        }
        else state = snap is null ? AlertsState.NoneSavedBefore
            : displayUtc - snap.ConfirmedUtc > AlertsConfirmedFor ? AlertsState.NotCheckedThen
            : AlertsState.Current;

        IReadOnlyList<UsgsAlert> alerts = state is AlertsState.Current or AlertsState.Stale && snap is not null ? snap.Alerts : [];
        return new VolcanoView(Markers(week, alerts), week, week is null,
            live && s.ReportFailing, live ? s.ReportCheckedUtc : null, alerts, state, live ? s.AlertsCheckedUtc : null, live && s.AlertsFailing);
    }

    private List<VolcanoMarker> Markers(WeeklyReport? week, IReadOnlyList<UsgsAlert> alerts)
    {
        var byVnum = new Dictionary<int, VolcanoMarker>();
        var alertOf = alerts.GroupBy(a => a.Vnum).ToDictionary(g => g.Key, g => g.First());
        if (week is not null)
            foreach (var item in week.Items)
            {
                if (byVnum.ContainsKey(item.Vnum)) continue;
                var known = list.Find(item.Vnum);
                if ((known?.Position ?? item.Position) is not { } pos) continue;
                alertOf.TryGetValue(item.Vnum, out var alert);
                byVnum[item.Vnum] = new VolcanoMarker(Id(item.Vnum), week.PublishedUtc, pos,
                    First(item.Name, alert?.Name, known?.Name), LinkOf(item.Vnum), item.Vnum,
                    First(known?.Country, item.Country, ""), item, week, alert);
            }
        foreach (var alert in alerts)
        {
            if (byVnum.ContainsKey(alert.Vnum) || list.Find(alert.Vnum) is not { } known) continue;
            byVnum[alert.Vnum] = new VolcanoMarker(Id(alert.Vnum), alert.NoticeSentUtc, known.Position,
                First(alert.Name, known.Name, ""), LinkOf(alert.Vnum), alert.Vnum, known.Country, null, null, alert);
        }
        return [.. byVnum.Values];
    }

    private static string Id(int vnum) => "vn" + vnum;

    private static Uri LinkOf(int vnum) => new($"https://volcano.si.edu/volcano.cfm?vn={vnum}");

    private static string First(params string?[] options) => options.FirstOrDefault(o => !string.IsNullOrWhiteSpace(o)) ?? "";

    private void Write(Func<State, State> update, bool save)
    {
        lock (_gate)
        {
            _state = update(_state);
            if (save && file is not null) Save(_state);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Save(State s)
    {
        var saved = new SavedFile(FileVersion, s.ReportCheckedUtc, s.AlertsCheckedUtc, [.. s.Reports],
            [.. s.Snapshots.Select(x => new SavedSnapshot(x.AtUtc, [.. x.Alerts], x.ConfirmedUtc))]);
        if (!AtomicFile.TryWriteAllText(file!, JsonSerializer.Serialize(saved, Json), out var error))
            log.Warn($"Could not save {Path.GetFileName(file)}", error);
    }
}
