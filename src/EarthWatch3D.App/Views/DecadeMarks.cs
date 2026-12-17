using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace EarthWatch3D.App.Views;

/// <summary>
/// The decades under the year bar's slider: a tick for each, and the year under as many as there is room for. Drawn behind
/// the slider, with the ticks where its thumb stands for those years.
/// </summary>
public sealed class DecadeMarks : FrameworkElement
{
    /// <summary>The slider's thumb. Its middle is half of this from either end at the first and the last year.</summary>
    public const double ThumbWidth = 20;
    private const double TickTop = 16, TickHeight = 6, LabelTop = 21, FontSize = 13;

    private static readonly Typeface Face = new("Segoe UI");
    private static readonly Brush TextBrush = Frozen(0xC8, 0xCD, 0xD8), TickBrush = Frozen(0x8A, 0x94, 0xAA);

    public static readonly DependencyProperty FirstYearProperty = DependencyProperty.Register(nameof(FirstYear), typeof(int), typeof(DecadeMarks),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LastYearProperty = DependencyProperty.Register(nameof(LastYear), typeof(int), typeof(DecadeMarks),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public int FirstYear { get => (int)GetValue(FirstYearProperty); set => SetValue(FirstYearProperty, value); }
    public int LastYear { get => (int)GetValue(LastYearProperty); set => SetValue(LastYearProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double perYear = (ActualWidth - ThumbWidth) / (LastYear - FirstYear);
        if (LastYear <= FirstYear || perYear * 10 < 5) return;   // no years, or no room
        double X(int year) => Math.Round(ThumbWidth / 2 + (year - FirstYear) * perYear);
        int firstDecade = (FirstYear + 9) / 10 * 10;
        for (int y = firstDecade; y <= LastYear; y += 10) dc.DrawRectangle(TickBrush, null, new Rect(X(y), TickTop, 1, TickHeight));

        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText Label(int year) => new(year.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, Face, FontSize, TextBrush, dip);
        double room = Label(2000).Width + 12;
        int every = new[] { 10, 20, 50, 100 }.FirstOrDefault(n => n * perYear >= room);
        if (every == 0) return;
        for (int y = (FirstYear + every - 1) / every * every; y <= LastYear; y += every)
        {
            var text = Label(y);
            dc.DrawText(text, new Point(Math.Clamp(X(y) - text.Width / 2, 0, ActualWidth - text.Width), LabelTop));
        }
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
