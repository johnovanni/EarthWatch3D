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
        Scene = new SceneController(Viewport, Overlay, Card, vm, this, store, zones, lightning, view, boundaries, log);
        Scene.HoverBlockers.Add(Details);
        Scene.HoverBlockers.Add(Strip);
        Scene.HoverBlockers.Add(TemperatureCard);
        Scene.TemperatureCard = TemperatureCard;
        Card.SizeChanged += (_, _) => PlaceDetails();
        PlaceDetails();
        Strip.SizeChanged += (_, _) => PlaceTemperatureCard();
        PlaceTemperatureCard();
    }

    public SceneController Scene { get; }

    // The details panel sits just below the Sun & Moon card, which changes height when it collapses.
    private void PlaceDetails() =>
        Details.Margin = new Thickness(12, Card.Margin.Top + Card.ActualHeight + 8, 12, 12);

    // The Temperature card sits at the bottom, just right of the layer strip, which is wider while it shows its labels.
    private void PlaceTemperatureCard() =>
        TemperatureCard.Margin = new Thickness(Strip.Margin.Left + Strip.ActualWidth + 8, 12, 12, 12);
}
