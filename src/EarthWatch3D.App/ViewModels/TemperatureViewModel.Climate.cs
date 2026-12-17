using System.Globalization;
using AstroCore.Earth;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EarthWatch3D.Core.Temperature;
using EarthWatch3D.Core.Temperature.Climate;
using GlobeCore.Geo;

namespace EarthWatch3D.App.ViewModels;

/// <summary>A year on the card's graph: NASA's own global average, as the difference from 1951–1980 in °C.</summary>
public sealed record ClimatePoint(int Year, double Celsius, bool IsPartial);

// The Climate view: the years since 1880, one at a time. Controllers.ClimateController supplies the record and the message,
// and calls Advance while the years play.
public partial class TemperatureViewModel
{
    public const double YearsPerSecond = 4;

    private int _index = -1;       // the year shown, in Record.Years; -1 with no record
    private bool _yearChosen;      // the user has moved the year, stepped or played since the app started
    private double _playedTo;      // where Play has come to, in years

    /// <summary>NASA's yearly maps, or null while there are none. Kept when the view is left.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecord)), NotifyPropertyChangedFor(nameof(GraphPoints))]
    [NotifyPropertyChangedFor(nameof(FirstYear)), NotifyPropertyChangedFor(nameof(LastYear))]
    [NotifyPropertyChangedFor(nameof(ShownYear)), NotifyPropertyChangedFor(nameof(SelectedYear)), NotifyPropertyChangedFor(nameof(YearLabel))]
    [NotifyPropertyChangedFor(nameof(YearNumber)), NotifyPropertyChangedFor(nameof(YearNote)), NotifyPropertyChangedFor(nameof(GlobalMeanText))]
    [NotifyPropertyChangedFor(nameof(FewMonthsNote))]
    [NotifyCanExecuteChangedFor(nameof(PlayYearsCommand)), NotifyCanExecuteChangedFor(nameof(StepYearCommand))]
    private ClimateRecord? _record;

    [ObservableProperty] private bool _isPlayingYears;

    /// <summary>The record is being read or downloaded, and there is none to show yet.</summary>
    [ObservableProperty] private bool _isClimateLoading;

    /// <summary>Why there is no map, or why the record may not be the newest; null when there is nothing to say.</summary>
    [ObservableProperty] private string? _climateMessage;

    /// <summary>The download failed with nothing saved: the card offers Try again.</summary>
    [ObservableProperty] private bool _canTryAgain;

    public event EventHandler? TryAgainRequested;

    public bool HasRecord => Record is not null;
    public int FirstYear => Record?.Years[0].Year ?? 0;
    public int LastYear => Record?.Years[^1].Year ?? 0;

    /// <summary>The year whose map the globe draws, or null with no record.</summary>
    public ClimateYear? ShownYear => Record is { } r && _index >= 0 ? r.Years[_index] : null;

    /// <summary>
    /// The year shown (0 with no record). Setting it stops Play and takes the nearest year the record has. Until
    /// the user chooses a year it is the record's last complete one, also of a newer record; after that it stays as the user
    /// left it until the app closes.
    /// </summary>
    public int SelectedYear
    {
        get => ShownYear?.Year ?? 0;
        set
        {
            if (Record is not { } record || value == SelectedYear) return;   // equal: the slider following the year
            IsPlayingYears = false;
            _yearChosen = true;
            ShowIndex(Nearest(record, value));
        }
    }

    /// <summary>"2025", or for the year in progress "2026 so far (Jan–Nov)".</summary>
    public string YearLabel => ShownYear?.Label ?? "";

    /// <summary>The label in two parts, so that the number can be larger: "2026" and "so far (Jan–Nov)".</summary>
    public string YearNumber => ShownYear?.Year.ToString(CultureInfo.InvariantCulture) ?? "";
    public string YearNote => YearLabel[YearNumber.Length..].TrimStart();

    /// <summary>"+2.1 °F (+1.2 °C) vs. 1951–1980 average": NASA's own value for the whole globe, not worked out from the map.</summary>
    public string GlobalMeanText => ShownYear is not { } year ? ""
        : year.GlobalMeanC is { } c ? TemperatureText.Difference(c) + " vs. 1951–1980 average"
        : "No global average yet";

    /// <summary>
    /// Said while the year in progress has fewer than 6 months, otherwise null: one month's map is much wilder than a year's, which
    /// could be taken for news when Play ends on it.
    /// </summary>
    public string? FewMonthsNote => ShownYear is { IsPartial: true, Months: < 6 and var months }
        ? $"Only {months} month{(months == 1 ? "" : "s")} so far: single months swing more than whole years."
        : null;

    /// <summary>A point for every year that has a global average.</summary>
    public IReadOnlyList<ClimatePoint> GraphPoints { get; private set; } = [];

    /// <summary>The tooltip at a place, such as "+2.3 °F (+1.3 °C) vs. 1951–1980 · 2025 · 52.0°N 3.0°W".</summary>
    public static string ClimateReading(double celsius, ClimateYear year, GeoPosition place) =>
        (double.IsNaN(celsius) ? "No data" : TemperatureText.Difference(celsius) + " vs. 1951–1980") + " · " + year.Label + " · " + GeoFormat.LatLon(place);

    /// <summary>
    /// Plays from the year shown, or pauses. From the last complete year (where the view opens) and from the year in progress it
    /// plays the whole record: one more year would be over at once.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasRecord))]
    private void PlayYears()
    {
        if (Record is not { } record) return;
        if (IsPlayingYears) { IsPlayingYears = false; return; }
        _yearChosen = true;
        if (_index >= LastComplete(record)) ShowIndex(0);
        _playedTo = SelectedYear;
        IsPlayingYears = true;
    }

    /// <summary>Moves to the record's next (1) or previous (-1) year, and stops Play.</summary>
    [RelayCommand(CanExecute = nameof(HasRecord))]
    private void StepYear(int by)
    {
        if (Record is not { } record) return;
        IsPlayingYears = false;
        _yearChosen = true;
        ShowIndex(Math.Clamp(_index + by, 0, record.Years.Count - 1));
    }

    [RelayCommand]
    private void TryAgain() => TryAgainRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Moves Play on by the time that has passed, so a slow machine skips years instead of falling behind. Stops on the last year.
    /// </summary>
    public void Advance(TimeSpan elapsed)
    {
        if (!IsPlayingYears || Record is not { } record) return;
        _playedTo += elapsed.TotalSeconds * YearsPerSecond;
        int year = (int)Math.Min(_playedTo, LastYear);
        int index = record.Years.Count - 1;
        while (index > 0 && record.Years[index].Year > year) index--;
        ShowIndex(index);
        if (year == LastYear) IsPlayingYears = false;
    }

    // Before the change is announced, so that everything told of it finds the year and the points that go with the record.
    partial void OnRecordChanged(ClimateRecord? oldValue, ClimateRecord? newValue)
    {
        GraphPoints = newValue is null ? []
            : [.. newValue.Years.Where(y => y.GlobalMeanC is not null).Select(y => new ClimatePoint(y.Year, y.GlobalMeanC!.Value, y.IsPartial))];
        if (newValue is null) _index = -1;
        else if (_yearChosen && oldValue is not null) _index = Nearest(newValue, oldValue.Years[_index].Year);
        else _index = LastComplete(newValue);
    }

    private static int LastComplete(ClimateRecord record)
    {
        for (int i = record.Years.Count - 1; i >= 0; i--)
            if (!record.Years[i].IsPartial) return i;
        return record.Years.Count - 1;
    }

    private static int Nearest(ClimateRecord record, int year)
    {
        int best = 0;
        for (int i = 1; i < record.Years.Count; i++)
            if (Math.Abs(record.Years[i].Year - year) < Math.Abs(record.Years[best].Year - year)) best = i;
        return best;
    }

    private void ShowIndex(int index)
    {
        if (index == _index) return;
        _index = index;
        OnPropertyChanged(nameof(ShownYear));
        OnPropertyChanged(nameof(SelectedYear));
        OnPropertyChanged(nameof(YearLabel));
        OnPropertyChanged(nameof(YearNumber));
        OnPropertyChanged(nameof(YearNote));
        OnPropertyChanged(nameof(GlobalMeanText));
        OnPropertyChanged(nameof(FewMonthsNote));
    }
}
