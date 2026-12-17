using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EarthWatch3D.App.Rendering;

/// <summary>
/// The dark plate behind a label on the globe while Temperature is on: label colors are made for a dark globe, not for the
/// bright temperature colors.
/// </summary>
internal static class LabelPlate
{
    private static readonly Thickness Padding = new(3, 0, 3, 0), Margin = new(-3, 0, 0, 0);
    // The cards' dark blue, nearly solid as on the Temperature card. At least 4.5:1 to every label color over any map color.
    private static readonly SolidColorBrush Brush = MakeBrush();

    /// <summary>Puts the plate behind a label, a little wider than the text, which stays where it is; or takes it away.</summary>
    public static void Set(TextBlock label, bool overTemperature)
    {
        if (overTemperature)
        {
            label.Background = Brush;
            label.Padding = Padding;
            label.Margin = Margin;
            return;
        }
        label.ClearValue(TextBlock.BackgroundProperty);
        label.ClearValue(TextBlock.PaddingProperty);
        label.ClearValue(FrameworkElement.MarginProperty);
    }

    private static SolidColorBrush MakeBrush()
    {
        var b = new SolidColorBrush(Color.FromArgb(0xF0, 0x10, 0x16, 0x24));
        b.Freeze();
        return b;
    }
}
