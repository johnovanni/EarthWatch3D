using System.Windows;
using System.Windows.Media.Media3D;
using AstroCore.Astronomy;
using AstroCore.Earth;
using EarthWatch3D.Core.Temperature;
using GlobeCore.Imaging;
using GlobeCore.Wpf.Layers;
using GlobeCore.Wpf.Rendering;

namespace EarthWatch3D.App.Layers;

/// <summary>
/// The Temperature layer: a global grid that colors the whole globe (above the clouds, below the US alert areas), and the
/// reading at the mouse. It has nothing to draw until <see cref="Show"/>. UI thread.
/// </summary>
/// <param name="width">The globe image's width.</param>
/// <param name="height">The globe image's height.</param>
public sealed class TemperatureLayer(int width, int height) : ImageLayer(LayerId, "Temperature", Order), IPickable
{
    public const string LayerId = "temperature";
    public const int Order = 15;

    private sealed record Shown(ScalarGrid Grid, bool Smooth, Func<double, GeoPosition, string> HoverText, IImageLayer Image);

    private Shown? _shown;

    public ImagePass Pass => ImagePass.Surface;

    public override IImageLayer? Current => _shown?.Image;

    /// <summary>Draws <paramref name="grid"/> in place of what was drawn before, and composes at once.</summary>
    /// <param name="smooth">True for values between the grid points, false for squares; the reading follows it too.</param>
    /// <param name="hoverText">The tooltip for a value (NaN where the grid has no data) and its place.</param>
    public void Show(ScalarGrid grid, ColorScale scale, bool smooth, Func<double, GeoPosition, string> hoverText)
    {
        ArgumentNullException.ThrowIfNull(hoverText);
        _shown = new Shown(grid, smooth, hoverText, new ScalarGridImageLayer(grid, scale, smooth, width, height, Order));
        InvalidateNow();
    }

    /// <summary>Removes what is drawn (the globe then shows its own colors), and composes at once.</summary>
    public void Clear()
    {
        if (_shown is null) return;
        _shown = null;
        InvalidateNow();
    }

    /// <summary>
    /// The reading at the mouse, for a hover only: if a click found one too, clicking the empty globe would no longer
    /// clear the selected event.
    /// </summary>
    public PickResult? HitTest(Point screen, Projector projector, bool hover)
    {
        if (!hover || !IsVisible || _shown is not { } shown || !projector.TryHitUnitSphere(screen, out Point3D p)) return null;
        var place = GeoPosition.FromVector(new Vector3d(p.X, p.Y, p.Z));
        double value = shown.Smooth
            ? shown.Grid.Smooth(place.LatitudeDeg, place.LongitudeDeg)
            : shown.Grid.Nearest(place.LatitudeDeg, place.LongitudeDeg);
        return new PickResult(LayerId, place, shown.HoverText(value, place));
    }
}
