using System.Text.Json.Serialization;
using AstroCore.Earth;
using EarthWatch3D.Core.Geo;
using EarthWatch3D.Core.Volcanoes;
using GlobeCore.Geo;

namespace EarthWatch3D.Core.Events;

public enum EventSource { Usgs, Gdacs, Nhc, Nws, Eonet, Volcano }

public abstract record EarthEvent(EventSource Source, string Id, DateTime TimeUtc, GeoPosition Location, string Title, Uri? Link);

public sealed record Earthquake(string Id, DateTime TimeUtc, GeoPosition Location, string Title, Uri? Link,
    double Magnitude, double DepthKm, string Place, DateTime UpdatedUtc) : EarthEvent(EventSource.Usgs, Id, TimeUtc, Location, Title, Link);

public sealed record WindArea(double ThresholdKmh, GeoPolygon Area);

/// <summary>How a replayed advisory was derived. LaterFixUtc is null when no later fix is known (a GDACS advisory stored later than its own todate fix); the position is then EarlierFix's.</summary>
public sealed record ReplayInfo(DateTime EarlierFixUtc, DateTime? LaterFixUtc, string HistorySource, bool IntensityKnown);

/// <summary>Id = storm key: "gdacs:&lt;eventid&gt;" or "nhc:&lt;id&gt;". TimeUtc = advisory issue time.</summary>
public sealed record CycloneAdvisory(EventSource Source, string Id, DateTime TimeUtc, GeoPosition Location, string Title, Uri? Link,
    string Name, double? WindKt, double? PressureHpa, IReadOnlyList<GeoLine> PastTrack, IReadOnlyList<GeoLine> ForecastTrack,
    IReadOnlyList<GeoPolygon> Cone, IReadOnlyList<WindArea> WindAreas) : EarthEvent(Source, Id, TimeUtc, Location, Title, Link)
{
    public int Category => SaffirSimpson.Category(WindKt);

    /// <summary>Past fixes with times, oldest first (empty when the feed gave none): at or before the advisory time for NHC, up to the episode's todate for GDACS. Part of equality.</summary>
    public IReadOnlyList<StormFix> History { get; init; } = [];

    /// <summary>Set only on advisories derived for a replay time; never cached and not part of equality.</summary>
    [JsonIgnore] public ReplayInfo? Replay { get; init; }

    public bool Equals(CycloneAdvisory? o) => o is not null && Source == o.Source && Id == o.Id && TimeUtc == o.TimeUtc
        && Location == o.Location && Title == o.Title && Link == o.Link && Name == o.Name && WindKt == o.WindKt
        && PressureHpa == o.PressureHpa && ListEquality.Equal(PastTrack, o.PastTrack)
        && ListEquality.Equal(ForecastTrack, o.ForecastTrack) && ListEquality.Equal(Cone, o.Cone)
        && ListEquality.Equal(WindAreas, o.WindAreas) && ListEquality.Equal(History, o.History);

    public override int GetHashCode() => HashCode.Combine(Source, Id, TimeUtc, Name, WindKt,
        ListEquality.Hash(PastTrack), ListEquality.Hash(ForecastTrack), HashCode.Combine(ListEquality.Hash(Cone), ListEquality.Hash(History)));
}

/// <summary>Why an alert ended at its <see cref="WeatherAlert.CancelledUtc"/>: a later Update replaced it, or a Cancel ended it.</summary>
public enum AlertEndReason { Superseded, Cancelled }

/// <summary>
/// TimeUtc = sent. Location = centroid of Areas, or (0,0) until zones load. Areas empty when only ZoneIds are given.
/// EndReason goes with CancelledUtc: Cancelled on a Cancel message itself; set by the store on an alert that a later
/// message references (Superseded by an Update, Cancelled by a Cancel).
/// </summary>
public sealed record WeatherAlert(string Id, DateTime TimeUtc, GeoPosition Location, string Title, Uri? Link,
    string EventType, string Severity, DateTime OnsetUtc, DateTime EndsUtc, DateTime? CancelledUtc,
    IReadOnlyList<GeoPolygon> Areas, IReadOnlyList<string> ZoneIds, string Description, IReadOnlyList<string>? SupersedesIds = null,
    AlertEndReason? EndReason = null) : EarthEvent(EventSource.Nws, Id, TimeUtc, Location, Title, Link)
{
    public bool Equals(WeatherAlert? o) => o is not null && Id == o.Id && TimeUtc == o.TimeUtc && Location == o.Location
        && Title == o.Title && Link == o.Link && EventType == o.EventType && Severity == o.Severity
        && OnsetUtc == o.OnsetUtc && EndsUtc == o.EndsUtc && CancelledUtc == o.CancelledUtc && EndReason == o.EndReason
        && ListEquality.Equal(Areas, o.Areas) && ListEquality.Equal(ZoneIds, o.ZoneIds) && Description == o.Description
        && ListEquality.Equal(SupersedesIds ?? [], o.SupersedesIds ?? []);

    public override int GetHashCode() => HashCode.Combine(Id, TimeUtc, EventType, Severity, EndsUtc, CancelledUtc,
        ListEquality.Hash(Areas), ListEquality.Hash(ZoneIds) ^ ListEquality.Hash(SupersedesIds ?? []));
}

public sealed record StormFix(DateTime TimeUtc, GeoPosition Position, double? WindKt);

/// <summary>TimeUtc = first fix; Location = last fix.</summary>
public sealed record EonetStorm(string Id, DateTime TimeUtc, GeoPosition Location, string Title, Uri? Link,
    IReadOnlyList<StormFix> Fixes, DateTime? ClosedUtc) : EarthEvent(EventSource.Eonet, Id, TimeUtc, Location, Title, Link)
{
    public bool Equals(EonetStorm? o) => o is not null && Id == o.Id && TimeUtc == o.TimeUtc && Location == o.Location
        && Title == o.Title && Link == o.Link && ClosedUtc == o.ClosedUtc && ListEquality.Equal(Fixes, o.Fixes);

    public override int GetHashCode() => HashCode.Combine(Id, TimeUtc, Title, ClosedUtc, ListEquality.Hash(Fixes));
}

/// <summary>One volcano on the map: from the newest weekly report, from a USGS alert, or both. Id is "vn" + the volcano number.</summary>
public sealed record VolcanoMarker(string Id, DateTime TimeUtc, GeoPosition Location, string Title, Uri? Link,
    int Vnum, string Country, WeeklyItem? Report, WeeklyReport? Week, UsgsAlert? Alert) : EarthEvent(EventSource.Volcano, Id, TimeUtc, Location, Title, Link);
