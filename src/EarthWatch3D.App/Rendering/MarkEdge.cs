using System.Windows.Media;

namespace EarthWatch3D.App.Rendering;

/// <summary>
/// The edge that flashes, quakes and storms get while Temperature is on. Their colors are the legends' and do not change,
/// but some are the very colors of the map (yellow and orange at 20 to 30 °C), so a dark edge sets them off. On the dark
/// ends of the scales (below about -20 °C and above about 40 °C) black does not show either: marks whose own color is
/// too dark there have a thin light line around the black. So on every map color the mark, its edge or that line has a
/// contrast of at least 3:1 (MarkReadabilityTests).
/// </summary>
internal static class MarkEdge
{
    public static readonly Color Dark = Colors.Black;
    public static readonly Color Light = Colors.White;
}
