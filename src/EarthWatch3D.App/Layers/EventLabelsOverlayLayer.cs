using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GlobeCore.Wpf.Layers;
using GlobeCore.Wpf.Rendering;

namespace EarthWatch3D.App.Layers;

/// <summary>
/// The labels of M5+ quakes and named storms on the overlay canvas, for the events of <see cref="EventsSceneLayer"/>
/// on the side of the globe facing the camera. While <see cref="OverTemperature"/> is set each has a dark plate behind it:
/// their colors are made for a dark globe. (Moved from SceneController: the labels half of UpdateEvents.)
/// </summary>
public sealed class EventLabelsOverlayLayer : OverlayLayer
{
    public const string LayerId = "event-labels";
    public const int Order = 200;

    private readonly EventsSceneLayer _events;
    private static readonly Thickness PlatePadding = new(3, 0, 3, 0), PlateMargin = new(-3, 0, 0, 0);
    // The cards' dark blue, nearly solid as on the Temperature card. At least 4.5:1 to every label color over any map color.
    private static readonly SolidColorBrush PlateBrush = MakePlateBrush();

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
            foreach (var t in _texts) SetPlate(t, value);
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
            SetPlate(added, _overTemperature);
        }
    }

    /// <summary>Puts the plate behind a label, a little wider than the text, which stays where it is; or takes it away.</summary>
    internal static void SetPlate(TextBlock label, bool overTemperature)
    {
        if (overTemperature)
        {
            label.Background = PlateBrush;
            label.Padding = PlatePadding;
            label.Margin = PlateMargin;
            return;
        }
        label.ClearValue(TextBlock.BackgroundProperty);
        label.ClearValue(TextBlock.PaddingProperty);
        label.ClearValue(FrameworkElement.MarginProperty);
    }

    private static SolidColorBrush MakePlateBrush()
    {
        var b = new SolidColorBrush(Color.FromArgb(0xF0, 0x10, 0x16, 0x24));
        b.Freeze();
        return b;
    }

    protected override void Clear(Canvas overlay)
    {
        _labels.Begin();
        _labels.End();
    }
}
