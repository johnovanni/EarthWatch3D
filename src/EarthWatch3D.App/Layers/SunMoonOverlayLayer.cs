using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using AstroCore.Earth;
using EarthWatch3D.App.Rendering;
using EarthWatch3D.App.ViewModels;
using GlobeCore.Earth;
using GlobeCore.Wpf.Layers;
using GlobeCore.Wpf.Rendering;

namespace EarthWatch3D.App.Layers;

/// <summary>
/// The Sun and Moon on the overlay canvas (<see cref="SunMoonOverlay"/>): an icon where each is in view, or an edge
/// arrow pointing to it, kept clear of the Sun &amp; Moon card and the Temperature card. (Moved from SceneController: the overlay half of
/// UpdateSunMoon, CardBounds, and HideAll while minimized.)
/// </summary>
public sealed class SunMoonOverlayLayer : OverlayLayer
{
    public const string LayerId = "sun-moon-arrows";
    public const int Order = 210;

    private readonly SunMoonOverlay _overlay;
    private readonly Canvas _canvas;
    private readonly FrameworkElement _card;
    private readonly SunMoonViewModel _sm;
    private FrameworkElement? _temperatureCard, _volcanoCard;
    private Rect _temperatureBounds = Rect.Empty;   // as last drawn around

    /// <param name="overlay">The canvas; the icons, arrows and labels are added to it now.</param>
    /// <param name="card">The Sun &amp; Moon card, which the edge arrows keep clear of. It and <paramref name="overlay"/> must share a parent.</param>
    public SunMoonOverlayLayer(Canvas overlay, FrameworkElement card, SunMoonViewModel sunMoon) : base(LayerId, "Sun and Moon arrows", Order)
    {
        _canvas = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _card = card ?? throw new ArgumentNullException(nameof(card));
        _sm = sunMoon ?? throw new ArgumentNullException(nameof(sunMoon));
        _overlay = new SunMoonOverlay(overlay);
        _sm.PropertyChanged += OnSunMoonChanged;
        _card.SizeChanged += OnCardSizeChanged;   // collapsing the card changes the area the arrows avoid
    }

    /// <summary>The labels are drawn over the bright temperature colors.</summary>
    public bool OverTemperature
    {
        get => _overlay.OverTemperature;
        set
        {
            if (_overlay.OverTemperature == value) return;
            _overlay.OverTemperature = value;
            Invalidate();   // the labels' width has changed
        }
    }

    /// <summary>The Temperature card, which the edge arrows keep clear of too. It must share the canvas's parent.</summary>
    public FrameworkElement? TemperatureCard
    {
        get => _temperatureCard;
        set
        {
            if (_temperatureCard is not null) _temperatureCard.LayoutUpdated -= OnLayoutUpdated;
            _temperatureCard = value;
            if (value is not null) value.LayoutUpdated += OnLayoutUpdated;
        }
    }

    /// <summary>The Volcanoes card, which sits just above the Temperature card (as wide): the arrows keep clear of both.</summary>
    public FrameworkElement? VolcanoCard
    {
        get => _volcanoCard;
        set
        {
            if (_volcanoCard is not null) _volcanoCard.LayoutUpdated -= OnLayoutUpdated;
            _volcanoCard = value;
            if (value is not null) value.LayoutUpdated += OnLayoutUpdated;
        }
    }

    // The lower left cards together (Rect.Empty when neither is shown).
    private Rect LowerLeftBounds()
    {
        var bounds = BoundsOf(_temperatureCard);
        bounds.Union(BoundsOf(_volcanoCard));
        return bounds;
    }

    public override void Render(Canvas overlay, Projector projector)
    {
        _temperatureBounds = LowerLeftBounds();
        var sm = _sm;
        double fraction = sm.MoonIlluminatedPercent / 100.0;
        var sun = sm.SubSolar.ToUnitVector();
        var moon = sm.SubLunar.ToUnitVector();
        double moonR = sm.MoonDistanceKm / EarthBody.RadiusKm;
        _overlay.Update(projector, new Vector3D(sun.X, sun.Y, sun.Z),
            new Point3D(moon.X * moonR, moon.Y * moonR, moon.Z * moonR), fraction, sm.MoonWaxing, BoundsOf(_card), _temperatureBounds);
    }

    /// <summary>Hides every element (the window was minimized).</summary>
    public void HideAll() => _overlay.HideAll();

    protected override void Clear(Canvas overlay) => _overlay.HideAll();

    /// <summary>Stops listening to the view model and the card (the window has closed).</summary>
    public void Close()
    {
        _sm.PropertyChanged -= OnSunMoonChanged;
        _card.SizeChanged -= OnCardSizeChanged;
        TemperatureCard = null;
        VolcanoCard = null;
    }

    private void OnSunMoonChanged(object? sender, PropertyChangedEventArgs e) => Invalidate();
    private void OnCardSizeChanged(object sender, SizeChangedEventArgs e) => Invalidate();

    // The Temperature card comes and goes, and moves with the layer strip's width and the window's height.
    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (LowerLeftBounds() != _temperatureBounds) Invalidate();
    }

    /// <summary>A card's rectangle in overlay coordinates, or Rect.Empty if it is not shown. Allocation-free.</summary>
    private Rect BoundsOf(FrameworkElement? card)
    {
        if (card is not { Visibility: Visibility.Visible, ActualWidth: > 0, ActualHeight: > 0 }) return Rect.Empty;
        // Both are children of the same grid, so the difference of their offsets in it is the card's offset in the overlay.
        var o = VisualTreeHelper.GetOffset(card) - VisualTreeHelper.GetOffset(_canvas);
        return new Rect(o.X, o.Y, card.ActualWidth, card.ActualHeight);
    }
}
