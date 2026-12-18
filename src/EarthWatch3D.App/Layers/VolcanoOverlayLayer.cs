using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using System.Windows.Threading;
using EarthWatch3D.App.Rendering;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.Core.Events;
using EarthWatch3D.Core.Volcanoes;
using GlobeCore.Wpf.Layers;
using GlobeCore.Wpf.Rendering;

namespace EarthWatch3D.App.Layers;

/// <summary>
/// The Volcanoes layer on the overlay canvas (<see cref="VolcanoStyle"/>): one triangle per volcano in the week's report or
/// with a raised USGS alert, the same size on screen at any zoom, on the side of the globe facing the camera; the names of new
/// eruptions beside them. Shows what <see cref="VolcanoStore.At"/> gives for the display time (live: the newest), and works it
/// out again when the store changes (on a feed thread: marshalled), the display time moves or live mode changes. A selected
/// volcano follows its marker, and the panel closes when the marker goes or the layer is hidden.
/// </summary>
public sealed class VolcanoOverlayLayer : OverlayLayer, IPickable
{
    public const string LayerId = "volcanoes";
    public const int Order = 190;

    /// <summary>The globe's radius in scene units: the markers sit on the surface.</summary>
    private const double SurfaceRadius = 1.0;

    /// <summary>The country name of US volcanoes in the Smithsonian list (and the report), whose alerts USGS gives.</summary>
    private const string UnitedStates = "United States";

    private static readonly Point[] Outer = VolcanoStyle.Triangle();
    private static readonly Point[] Inner = VolcanoStyle.Triangle(VolcanoStyle.EdgeWidth / 2 + VolcanoStyle.OutlineWidth);

    private readonly MainViewModel _vm;
    private readonly Dispatcher _dispatcher;
    private readonly LabelOverlay _labels;
    private readonly List<TextBlock> _texts = [];   // the label overlay's text blocks, which it makes as needed and keeps
    private readonly List<Mark> _marks = [];        // made as needed and kept; hidden when unused
    private readonly Dictionary<Color, SolidColorBrush> _brushes = [];
    private VolcanoView _view;
    private int _storeChangePending;
    private bool _overTemperature, _closed;

    /// <param name="overlay">The canvas the markers and labels go on; they are added the first time they are drawn.</param>
    /// <param name="dispatcher">The UI thread's dispatcher (the store changes on feed threads).</param>
    public VolcanoOverlayLayer(MainViewModel vm, Canvas overlay, Dispatcher dispatcher) : base(LayerId, "Volcanoes", Order)
    {
        _vm = vm ?? throw new ArgumentNullException(nameof(vm));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _labels = new LabelOverlay(overlay ?? throw new ArgumentNullException(nameof(overlay)));
        Source = "Smithsonian / USGS";
        _view = Compute();
        _vm.Layers.VolcanoesLegend = VolcanoText.ReportLegend(_view.Week, _vm.Timeline.IsLive);
        _vm.Volcanoes.Changed += OnStoreChanged;
        _vm.DisplayTimeChanged += OnDisplayTimeChanged;
        _vm.Timeline.PropertyChanged += OnTimelineChanged;
        PropertyChanged += OnOwnPropertyChanged;
    }

    /// <summary>What the layer shows now.</summary>
    public VolcanoView View => _view;

    /// <summary>The labels are drawn over the bright temperature colors: each has a dark plate (<see cref="LabelPlate"/>).</summary>
    public bool OverTemperature
    {
        get => _overTemperature;
        set
        {
            if (_overTemperature == value) return;
            _overTemperature = value;
            foreach (var t in _texts) LabelPlate.Set(t, value);
        }
    }

    /// <summary>Works out what is shown at the display time (UI thread); redraws if it changed, and lets a selected volcano follow.</summary>
    public void Refresh()
    {
        var next = Compute();
        bool changed = !next.Markers.SequenceEqual(_view.Markers) || next.AlertsState != _view.AlertsState
                       || next.AlertsCheckedUtc != _view.AlertsCheckedUtc;
        _view = next;
        _vm.Layers.VolcanoesLegend = VolcanoText.ReportLegend(next.Week, _vm.Timeline.IsLive);
        if (IsVisible) _vm.Selection.FollowVolcanoes(next.Markers);
        if (changed) Invalidate();
    }

    /// <summary>Stops listening to the view model and the store (the window has closed).</summary>
    public void Close()
    {
        _closed = true;
        _vm.Volcanoes.Changed -= OnStoreChanged;
        _vm.DisplayTimeChanged -= OnDisplayTimeChanged;
        _vm.Timeline.PropertyChanged -= OnTimelineChanged;
        PropertyChanged -= OnOwnPropertyChanged;
    }

    private VolcanoView Compute() => _vm.Volcanoes.At(_vm.DisplayTimeUtc, _vm.Timeline.IsLive);

    // ---------------------------------------------------------------- drawing

    public override void Render(Canvas overlay, Projector projector)
    {
        int used = 0;
        var newOnes = new List<(string Name, Point At)>();
        foreach (var m in _view.Markers)
        {
            if (!TryScreen(projector, m, out var s) || !projector.IsOnScreen(s, VolcanoStyle.RingRadius * 2)) continue;
            if (used == _marks.Count) _marks.Add(new Mark(overlay));
            _marks[used++].Show(s, VolcanoStyle.LookOf(m), BrushOf);
            if (m.Report is { Kind: EruptionKind.New }) newOnes.Add((m.Title, s));
        }
        for (int i = used; i < _marks.Count; i++) _marks[i].Hide();

        int before = overlay.Children.Count;
        _labels.Begin();
        foreach (var (name, at) in newOnes)
            _labels.TryAdd(name, new Point(at.X + VolcanoStyle.LabelOffset, at.Y), VolcanoStyle.LabelColor, fontSize: VolcanoStyle.LabelFontSize);
        _labels.End();
        for (int i = before; i < overlay.Children.Count; i++)
        {
            if (overlay.Children[i] is not TextBlock added) continue;
            _texts.Add(added);
            LabelPlate.Set(added, _overTemperature);
        }
    }

    protected override void Clear(Canvas overlay)
    {
        foreach (var m in _marks) m.Hide();
        _labels.Begin();
        _labels.End();
    }

    /// <summary>
    /// Where the marker is on screen, if it is on the side of the globe facing the camera: the eye above the point's horizon
    /// plane (as <see cref="MarkerHover.IsOnVisibleSide"/> and the event labels).
    /// </summary>
    private static bool TryScreen(Projector projector, VolcanoMarker m, out Point screen)
    {
        screen = default;
        var u = m.Location.ToUnitVector();
        var unit = new Vector3D(u.X, u.Y, u.Z);
        if (Vector3D.DotProduct((Vector3D)projector.Eye, unit) <= SurfaceRadius) return false;
        return projector.TryProject((Point3D)(unit * SurfaceRadius), out screen);
    }

    private SolidColorBrush BrushOf(Color c)
    {
        if (!_brushes.TryGetValue(c, out var b))
        {
            b = new SolidColorBrush(c);
            b.Freeze();
            _brushes[c] = b;
        }
        return b;
    }

    // ---------------------------------------------------------------- picking

    public PickResult? HitTest(Point screen, Projector projector, bool hover)
    {
        VolcanoMarker? best = null;
        double bestDistance = VolcanoStyle.PickRadius;
        foreach (var m in _view.Markers)
        {
            if (!TryScreen(projector, m, out var s)) continue;
            double d = (s - screen).Length;
            if (d > bestDistance) continue;
            best = m;
            bestDistance = d;
        }
        return best is null ? null : new PickResult(LayerId, best, HoverText(best));
    }

    /// <summary>
    /// The hover line. A US volcano also says what is known of its USGS alert when that is not a current check: while the
    /// checks fail, when the alerts were last checked (its alert, or its having none, is as old as that check); when the
    /// alerts are unknown (live, no success for over 24 hours), since when; before the first check, that it has not been
    /// checked. In a replay when the alerts were not checked, nothing is said about levels (the card says why).
    /// </summary>
    private string HoverText(VolcanoMarker m)
    {
        var text = VolcanoText.HoverText(m);
        if (m.Alert is null && m.Country != UnitedStates) return text;
        return _view.AlertsState switch
        {
            AlertsState.Stale when _view.AlertsCheckedUtc is { } at => text + " · " + VolcanoText.AlertsAsOf(at, _vm.NowUtc),
            AlertsState.Unknown => text + " · " + VolcanoText.AlertUnknown(_view.AlertsCheckedUtc),
            AlertsState.NotYetChecked => text + " · " + VolcanoText.AlertsNotCheckedYet,
            _ => text,
        };
    }

    // ---------------------------------------------------------------- inputs

    private void OnDisplayTimeChanged(object? sender, EventArgs e) => Refresh();

    private void OnTimelineChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TimelineViewModel.IsLive)) Refresh();
    }

    // Called on the feed thread that wrote the store. Only a flag crosses threads; the store is read on the UI thread.
    private void OnStoreChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _storeChangePending, 1) == 1) return;
        _dispatcher.BeginInvoke(() =>
        {
            Volatile.Write(ref _storeChangePending, 0);
            if (!_closed) Refresh();
        });
    }

    // Hidden (switched off, or the Climate view): a selected volcano's panel closes. Shown again: it is worked out afresh.
    private void OnOwnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IsVisible)) return;
        if (_dispatcher.CheckAccess()) FollowVisibility();
        else _dispatcher.BeginInvoke(FollowVisibility);
    }

    private void FollowVisibility()
    {
        if (_closed) return;
        if (IsVisible) Refresh();
        else _vm.Selection.FollowVolcanoes([]);
    }

    // ---------------------------------------------------------------- one marker's shapes

    /// <summary>
    /// One marker: a small canvas at the volcano's screen point holding the ring (a dark edge under the colored ring), the
    /// triangle (outline color with a dark edge) and its interior. Behind the labels on the overlay (Z index −1).
    /// </summary>
    private sealed class Mark
    {
        private readonly Canvas _root = new() { IsHitTestVisible = false };
        private readonly Ellipse _ringEdge, _ring;
        private readonly Polygon _outer, _inner;

        public Mark(Canvas overlay)
        {
            const double r = VolcanoStyle.RingRadius, w = VolcanoStyle.RingWidth, e = VolcanoStyle.EdgeWidth;
            _ringEdge = Ring(r, w + 2 * e);
            _ring = Ring(r, w);
            _outer = new Polygon { Points = new PointCollection(Outer), StrokeThickness = e, StrokeLineJoin = PenLineJoin.Round };
            _inner = new Polygon { Points = new PointCollection(Inner) };
            foreach (var shape in new Shape[] { _ringEdge, _ring, _outer, _inner }) _root.Children.Add(shape);
            Panel.SetZIndex(_root, -1);
            overlay.Children.Add(_root);
        }

        // An ellipse draws its stroke inside its bounds: the bounds are the ring's middle radius plus half its width.
        private static Ellipse Ring(double radius, double width)
        {
            double size = 2 * (radius + width / 2);
            var ring = new Ellipse { Width = size, Height = size, StrokeThickness = width };
            Canvas.SetLeft(ring, -size / 2);
            Canvas.SetTop(ring, -size / 2);
            return ring;
        }

        public void Show(Point at, VolcanoLook look, Func<Color, SolidColorBrush> brush)
        {
            Canvas.SetLeft(_root, at.X);
            Canvas.SetTop(_root, at.Y);
            _outer.Fill = brush(look.Outline);
            _outer.Stroke = brush(VolcanoStyle.Edge);
            _inner.Fill = brush(look.Interior);
            SetShown(_inner, look.Interior != look.Outline);
            if (look.Ring is { } ring)
            {
                _ring.Stroke = brush(ring);
                _ringEdge.Stroke = brush(VolcanoStyle.Edge);
            }
            SetShown(_ring, look.Ring is not null);
            SetShown(_ringEdge, look.Ring is not null);
            SetShown(_root, true);
        }

        public void Hide() => SetShown(_root, false);

        private static void SetShown(UIElement e, bool shown)
        {
            var v = shown ? Visibility.Visible : Visibility.Collapsed;
            if (e.Visibility != v) e.Visibility = v;
        }
    }
}
