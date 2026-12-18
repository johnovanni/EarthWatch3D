using System.ComponentModel;
using System.Windows;
using EarthWatch3D.App.Controllers;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.Core.Events;
using EarthWatch3D.Core.Feeds.Nws;
using EarthWatch3D.Core.Geo;
using EarthWatch3D.Core.Lightning;
using GlobeCore.Logging;
using GlobeCore.Regions;

namespace EarthWatch3D.App;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel vm, EventStore store, ZoneCache zones, ILightningSource lightning, ViewState view,
                      Task<CurrentBoundaries> boundaries, IAppLog? log = null)
    {
        InitializeComponent();
        DataContext = vm;
        var smallest = SmallestSize(SystemParameters.WorkArea.Size);
        (MinWidth, MinHeight) = (smallest.Width, smallest.Height);
        Scene = new SceneController(Viewport, Overlay, Card, vm, this, store, zones, lightning, view, boundaries, log);
        Scene.HoverBlockers.Add(Details);
        Scene.HoverBlockers.Add(Strip);
        Scene.HoverBlockers.Add(TemperatureCard);
        Scene.TemperatureCard = TemperatureCard;
        Scene.HoverBlockers.Add(VolcanoCard);
        Scene.VolcanoCard = VolcanoCard;
        Card.SizeChanged += (_, _) => PlaceDetails();
        PlaceDetails();
        Strip.SizeChanged += (_, _) => PlaceTemperatureCard();
        TemperatureCard.SizeChanged += (_, _) => PlaceVolcanoCard();
        // Visibility itself, not IsVisible: that stays false until the window is shown.
        DependencyPropertyDescriptor.FromProperty(VisibilityProperty, typeof(UIElement)).AddValueChanged(TemperatureCard, (_, _) => PlaceVolcanoCard());
        PlaceTemperatureCard();
    }

    /// <summary>At this size (with the frame and title bar) the Climate card, the tallest, and either bar still fit.</summary>
    internal const double SmallestWidth = 1010, SmallestHeight = 625;

    /// <summary>The window's smallest size: the above, but never more than the screen has room for.</summary>
    internal static Size SmallestSize(Size screen) => new(Math.Min(SmallestWidth, screen.Width), Math.Min(SmallestHeight, screen.Height));

    public SceneController Scene { get; }

    // The details panel sits just below the Sun & Moon card, which changes height when it collapses.
    private void PlaceDetails() =>
        Details.Margin = new Thickness(12, Card.Margin.Top + Card.ActualHeight + 8, 12, 12);

    // The Temperature card sits at the bottom, just right of the layer strip, which is wider while it shows its labels.
    private void PlaceTemperatureCard()
    {
        TemperatureCard.Margin = new Thickness(Strip.Margin.Left + Strip.ActualWidth + 8, 12, 12, 12);
        PlaceVolcanoCard();
    }

    // The Volcanoes card is in the same place and as wide; while the Temperature card shows, it sits just above it.
    private void PlaceVolcanoCard()
    {
        var below = TemperatureCard.Visibility == Visibility.Visible ? TemperatureCard.ActualHeight + 8 : 0;
        var left = TemperatureCard.Margin.Left;
        var margin = new Thickness(left, 12, 12, 12 + below);
        if (VolcanoCard.Margin != margin) VolcanoCard.Margin = margin;
    }
}
