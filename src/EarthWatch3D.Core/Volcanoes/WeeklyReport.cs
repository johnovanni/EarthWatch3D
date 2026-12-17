using AstroCore.Earth;

namespace EarthWatch3D.Core.Volcanoes;

public enum EruptionKind { New, Continuing }

/// <summary>One volcano in the weekly report; text is as the Smithsonian/USGS sent it.</summary>
public sealed record WeeklyItem(int Vnum, string Name, string Country, EruptionKind Kind, string Title, string Summary, GeoPosition? Position);

/// <summary>The Smithsonian/USGS weekly volcanic activity report: the week it covers and its volcanoes.</summary>
public sealed record WeeklyReport(DateOnly From, DateOnly To, DateTime PublishedUtc, IReadOnlyList<WeeklyItem> Items);
