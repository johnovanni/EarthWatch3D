using System.Windows;
using System.Windows.Media;
using EarthWatch3D.Core.Events;
using EarthWatch3D.Core.Volcanoes;

namespace EarthWatch3D.App.Rendering;

/// <summary>A volcano marker's colors: the triangle's outline and interior, and the USGS ring (null for none).</summary>
public readonly record struct VolcanoLook(Color Outline, Color Interior, Color? Ring);

/// <summary>
/// How the Volcanoes layer draws (spec §3): an upward triangle, filled white for new eruptive activity and a white outline
/// with a dark interior for continuing activity; a US volcano with a raised USGS alert has a ring in the aviation color code,
/// and, if it is not in the week's report, its triangle is outlined in that color instead of white. A thin dark edge keeps
/// every part readable over clouds, bright land and the temperature colors. Sizes are screen pixels, the same at any zoom.
/// </summary>
public static class VolcanoStyle
{
    public const double TriangleSide = 14, EdgeWidth = 1.5;
    /// <summary>The width of the colored band of an outlined triangle, inside its dark edge.</summary>
    public const double OutlineWidth = 1.5;
    /// <summary>The ring's radius (to the middle of its stroke) and width.</summary>
    public const double RingRadius = 12, RingWidth = 3;
    /// <summary>How close (in screen pixels) the mouse must be to a marker's center.</summary>
    public const double PickRadius = 10;
    /// <summary>
    /// Where a name label is placed, right of the marker's center. <see cref="GlobeCore.Wpf.Rendering.LabelOverlay.TryAdd"/>
    /// starts the text 6 px further right, so it begins 16 px from the center: clear of the ring (its outer edge, dark edge
    /// included, is 15 px out).
    /// </summary>
    public const double LabelOffset = 10;
    public const double LabelFontSize = 12;

    public static readonly Color Edge = Color.FromRgb(0x1A, 0x1A, 0x1A);
    public static readonly Color Fill = Color.FromRgb(0xFF, 0xFF, 0xFF);
    public static readonly Color ContinuingInterior = Color.FromRgb(0x1A, 0x1A, 0x1A);
    public static readonly Color Yellow = Color.FromRgb(0xFF, 0xD4, 0x00);
    public static readonly Color Orange = Color.FromRgb(0xFF, 0x8C, 0x00);
    public static readonly Color Red = Color.FromRgb(0xE0, 0x00, 0x00);
    /// <summary>A color code the app does not know: the hover names it as sent.</summary>
    public static readonly Color UnknownRing = Color.FromRgb(0x9A, 0xA0, 0xA6);
    public static readonly Color LabelColor = Color.FromRgb(0xF0, 0xF0, 0xF0);

    /// <summary>The ring color for a USGS aviation color code (YELLOW, ORANGE, RED; any other is gray).</summary>
    public static Color RingColor(string? colorCode) => (colorCode ?? "").Trim().ToUpperInvariant() switch
    {
        "YELLOW" => Yellow,
        "ORANGE" => Orange,
        "RED" => Red,
        _ => UnknownRing,
    };

    public static VolcanoLook LookOf(VolcanoMarker m)
    {
        ArgumentNullException.ThrowIfNull(m);
        Color? ring = m.Alert is { } a ? RingColor(a.ColorCode) : null;
        if (m.Report is { Kind: EruptionKind.New }) return new VolcanoLook(Fill, Fill, ring);
        if (m.Report is not null || ring is not { } alertColor) return new VolcanoLook(Fill, ContinuingInterior, ring);
        return new VolcanoLook(alertColor, ContinuingInterior, ring);   // alert only: outlined in the alert color
    }

    /// <summary>The triangle's corners around its center (its centroid), pointing up; <paramref name="inset"/> pulls each side in.</summary>
    public static Point[] Triangle(double inset = 0)
    {
        double inradius = TriangleSide / (2 * Math.Sqrt(3));
        double k = Math.Max(0, inradius - inset) / inradius;
        double half = TriangleSide / 2 * k, h = TriangleSide * Math.Sqrt(3) / 2 * k;
        return [new Point(0, -2 * h / 3), new Point(half, h / 3), new Point(-half, h / 3)];
    }
}
