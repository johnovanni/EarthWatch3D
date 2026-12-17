using System.Windows.Controls;
using EarthWatch3D.App.Rendering;
using GlobeCore.Wpf.Layers;
using GlobeCore.Wpf.Rendering;

namespace EarthWatch3D.App.Layers;

/// <summary>
/// The labels of M5+ quakes and named storms on the overlay canvas, for the events of <see cref="EventsSceneLayer"/>
/// on the side of the globe facing the camera. While <see cref="OverTemperature"/> is set each has a dark plate behind it
/// (<see cref="LabelPlate"/>). (Moved from SceneController: the labels half of UpdateEvents.)
/// </summary>
public sealed class EventLabelsOverlayLayer : OverlayLayer
{
    public const string LayerId = "event-labels";
    public const int Order = 200;

    private readonly EventsSceneLayer _events;
    private readonly LabelOverlay _labels;
    private readonly List<TextBlock> _texts = [];   // the overlay's text blocks, which it makes as needed and keeps
    private bool _overTemperature;

    /// <param name="overlay">The canvas the labels go on. Its text blocks are added the first time they are needed.</param>
    public EventLabelsOverlayLayer(EventsSceneLayer events, Canvas overlay) : base(LayerId, "Event labels", Order)
    {
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _labels = new LabelOverlay(overlay ?? throw new ArgumentNullException(nameof(overlay)));
    }

    /// <summary>The labels are drawn over the bright temperature colors.</summary>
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

    public override void Render(Canvas overlay, Projector projector)
    {
        int before = overlay.Children.Count;   // the canvas also holds the Sun's and Moon's labels
        _events.DrawLabels(_labels, projector);
        for (int i = before; i < overlay.Children.Count; i++)
        {
            if (overlay.Children[i] is not TextBlock added) continue;
            _texts.Add(added);
            LabelPlate.Set(added, _overTemperature);
        }
    }

    protected override void Clear(Canvas overlay)
    {
        _labels.Begin();
        _labels.End();
    }
}
