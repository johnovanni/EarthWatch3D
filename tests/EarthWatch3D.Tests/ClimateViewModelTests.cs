using System.IO;
using System.Windows.Media;
using AstroCore.Earth;
using EarthWatch3D.App.Rendering;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.Core.Events;
using EarthWatch3D.Core.Temperature;
using EarthWatch3D.Core.Temperature.Climate;

namespace EarthWatch3D.Tests;

internal static class ClimateTestRecords
{
    public static string Sample(string f) => Path.Combine(AppContext.BaseDirectory, "Samples", f);
    private static readonly string Table = File.ReadAllText(Sample("gistemp_global.csv"));

    /// <summary>NASA's maps of 1880, 1881, 2025 and the months so far of 2026: the years in the sample.</summary>
    public static IReadOnlyList<ClimateYear> SampleYears { get; } = Gistemp.Read(File.ReadAllBytes(Sample("gistemp_sample.nc.gz")), Table);

    private static readonly ScalarGrid NoMap = new(180, 90, -89, 2, -179, 2, [.. Enumerable.Repeat(float.NaN, 180 * 90)]);

    /// <summary>Every year from 1880 with NASA's own global averages; the years not in the sample have a map with no data.</summary>
    public static ClimateRecord Full { get; } = new(Gistemp.WithGlobalMeans(
        [.. Enumerable.Range(1880, 147).Select(y => SampleYears.FirstOrDefault(s => s.Year == y) ?? new ClimateYear(y, 12, 12, false, NoMap, null))], Table),
        new DateTime(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc));

    /// <summary>The same with only so many months of 2026 (their map and average are the eleven months': only the labels matter).</summary>
    public static ClimateRecord WithMonthsOf2026(int months) => Full with
    {
        Years = [.. Full.Years.Select(y => y.IsPartial ? y with { Months = months, LastMonth = months } : y)],
    };

    /// <summary>The same up to the end of <paramref name="lastYear"/>.</summary>
    public static ClimateRecord UpTo(int lastYear) => Full with { Years = [.. Full.Years.Where(y => y.Year <= lastYear)] };
}

/// <summary>The Climate view's years, words and Play.</summary>
public class ClimateViewModelTests
{
    private static TemperatureViewModel InClimate(ClimateRecord? record = null) =>
        new() { IsOn = true, View = TemperatureView.Climate, Record = record ?? ClimateTestRecords.Full };

    private static void Years(TemperatureViewModel vm, double years) => vm.Advance(TimeSpan.FromSeconds(years / 4));

    [Fact]
    public void TheFirstOpeningShowsTheLastCompleteYearAndLaterOnesKeepTheYear()
    {
        var vm = InClimate();
        Assert.Equal((1880, 2026, 2025), (vm.FirstYear, vm.LastYear, vm.SelectedYear));
        Assert.Equal(2025, vm.ShownYear!.Year);
        vm.SelectedYear = 1944;
        vm.View = TemperatureView.Now;
        vm.View = TemperatureView.Climate;
        Assert.Equal(1944, vm.SelectedYear);
        vm.IsOn = false;
        vm.IsOn = true;
        Assert.Equal(1944, vm.SelectedYear);

        vm.Record = ClimateTestRecords.UpTo(2025);   // another download: the year stays
        Assert.Equal((1944, 2025), (vm.SelectedYear, vm.LastYear));
        vm.SelectedYear = 2025;
        vm.Record = ClimateTestRecords.UpTo(2020);   // unless it is gone
        Assert.Equal(2020, vm.SelectedYear);
    }

    [Fact]
    public void UntilAYearIsChosenANewRecordShowsItsLastCompleteYear()
    {
        foreach (var choose in new Action<TemperatureViewModel>?[]
                 {
                     null, vm => vm.StepYearCommand.Execute(1), vm => vm.SelectedYear = 2010,
                     vm => { vm.PlayYearsCommand.Execute(null); vm.PlayYearsCommand.Execute(null); },
                 })
        {
            var vm = InClimate(ClimateTestRecords.UpTo(2020));
            vm.View = TemperatureView.Now;             // opening and closing chooses nothing
            vm.View = TemperatureView.Climate;
            choose?.Invoke(vm);
            int before = vm.SelectedYear;
            vm.Record = ClimateTestRecords.Full;
            Assert.Equal(choose is null ? 2025 : before, vm.SelectedYear);
        }
    }

    [Fact]
    public void ANewLastYearThatArrivesDuringPlayIsPlayedToo()
    {
        var vm = InClimate(ClimateTestRecords.UpTo(2024));
        vm.SelectedYear = 2020;
        vm.PlayYearsCommand.Execute(null);
        Years(vm, 2.5);
        vm.Record = ClimateTestRecords.Full;
        Assert.Equal((true, 2022), (vm.IsPlayingYears, vm.SelectedYear));
        Years(vm, 2);
        Assert.Equal((true, 2024), (vm.IsPlayingYears, vm.SelectedYear));   // the old last year
        Years(vm, 2);
        Assert.Equal((false, 2026), (vm.IsPlayingYears, vm.SelectedYear));
    }

    [Fact]
    public void SwitchingOffAndOnOpensNow()
    {
        var vm = InClimate();
        vm.IsOn = false;
        Assert.Equal((TemperatureView.Now, false), (vm.View, vm.IsClimate));
        vm.IsOn = true;
        Assert.Equal((TemperatureView.Now, false), (vm.View, vm.IsClimate));
        Assert.Equal((true, false), (vm.ShowsNow, vm.ShowsClimate));
    }

    [Fact]
    public void TheSwitchOnTheCardChoosesTheView()
    {
        var vm = new TemperatureViewModel { IsOn = true };
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.ShowsClimate = true;
        Assert.True(vm.IsClimate);
        Assert.Contains(nameof(vm.ShowsNow), changed);
        Assert.Contains(nameof(vm.ShowsClimate), changed);
        vm.ShowsClimate = false;   // the button that is let go says so too: the other one decides
        Assert.True(vm.IsClimate);
        vm.ShowsNow = true;
        Assert.False(vm.IsClimate);
    }

    [Fact]
    public void PlayMovesFourYearsASecondByElapsedTimeAndStopsOnTheLastYear()
    {
        var vm = InClimate();
        vm.SelectedYear = 1990;
        Years(vm, 4);
        Assert.Equal(1990, vm.SelectedYear);   // not playing
        vm.PlayYearsCommand.Execute(null);
        Assert.Equal((true, 1990), (vm.IsPlayingYears, vm.SelectedYear));
        for (int i = 0; i < 60; i++) vm.Advance(TimeSpan.FromSeconds(1 / 60.0));
        Years(vm, 0.01);
        Assert.Equal(1994, vm.SelectedYear);
        Years(vm, 12.5);                       // a slow frame: years are skipped, not owed
        Assert.Equal(2006, vm.SelectedYear);
        Years(vm, 0.5);
        Assert.Equal(2007, vm.SelectedYear);

        vm.PlayYearsCommand.Execute(null);     // pause
        Years(vm, 8);
        Assert.Equal((false, 2007), (vm.IsPlayingYears, vm.SelectedYear));
        vm.PlayYearsCommand.Execute(null);
        Years(vm, 500);
        Assert.Equal((false, 2026), (vm.IsPlayingYears, vm.SelectedYear));
        Assert.Equal("2026 so far (Jan–Nov)", vm.YearLabel);

        vm.PlayYearsCommand.Execute(null);     // from the last year: from the start
        Assert.Equal((true, 1880), (vm.IsPlayingYears, vm.SelectedYear));
    }

    [Theory, InlineData(2026), InlineData(2025)]   // NASA's file with and without a year in progress
    public void TheFirstPressOfPlayAfterOpeningPlaysTheWholeRecordInAbout37Seconds(int lastYear)
    {
        var vm = InClimate(ClimateTestRecords.UpTo(lastYear));
        Assert.Equal(2025, vm.SelectedYear);
        vm.PlayYearsCommand.Execute(null);
        Assert.Equal((true, 1880), (vm.IsPlayingYears, vm.SelectedYear));
        int frames = 0;
        for (; vm.IsPlayingYears && frames < 10_000; frames++) vm.Advance(TimeSpan.FromSeconds(1 / 30.0));
        Assert.InRange(frames / 30.0, 36, 37);
        Assert.Equal(lastYear, vm.SelectedYear);
    }

    [Theory, InlineData(2024, 2024), InlineData(2025, 1880), InlineData(2026, 1880)]
    public void PlayAfterAPauseGoesOnUnlessTheLastCompleteYearWasReached(int pausedIn, int playsFrom)
    {
        var vm = InClimate();
        vm.SelectedYear = 2020;
        vm.PlayYearsCommand.Execute(null);
        Years(vm, pausedIn - 2020 + (pausedIn < 2026 ? 0.5 : 0));
        if (vm.IsPlayingYears) vm.PlayYearsCommand.Execute(null);
        Assert.Equal((false, pausedIn), (vm.IsPlayingYears, vm.SelectedYear));
        vm.PlayYearsCommand.Execute(null);
        Assert.Equal((true, playsFrom), (vm.IsPlayingYears, vm.SelectedYear));
    }

    [Fact]
    public void AYearOfFewerThanSixMonthsSaysThatSingleMonthsSwingMore()
    {
        foreach (var (months, note) in new[]
                 {
                     (1, "Only 1 month so far: single months swing more than whole years."),
                     (2, "Only 2 months so far: single months swing more than whole years."),
                     (5, "Only 5 months so far: single months swing more than whole years."),
                     (6, null), (11, null),
                 })
        {
            var vm = InClimate(ClimateTestRecords.WithMonthsOf2026(months));
            Assert.Null(vm.FewMonthsNote);   // 2025
            var changed = new List<string?>();
            vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            vm.SelectedYear = 2026;
            Assert.Equal(note, vm.FewMonthsNote);
            Assert.Contains(nameof(vm.FewMonthsNote), changed);
        }
        Assert.Null(new TemperatureViewModel().FewMonthsNote);
    }

    [Fact]
    public void MovingTheYearOrAStepOrLeavingStopsPlay()
    {
        var vm = InClimate();
        vm.SelectedYear = 1950;
        foreach (var act in new Action[]
                 {
                     () => vm.SelectedYear = 1960, () => vm.StepYearCommand.Execute(1), () => vm.StepYearCommand.Execute(-1),
                     () => vm.View = TemperatureView.Now, () => vm.IsOn = false,
                 })
        {
            (vm.IsOn, vm.View) = (true, TemperatureView.Climate);
            vm.PlayYearsCommand.Execute(null);
            Years(vm, 2);
            Assert.True(vm.IsPlayingYears);
            act();
            Assert.False(vm.IsPlayingYears);
        }
        Assert.Equal(1968, vm.SelectedYear);   // 1952, 60; 62, 63; 65, 64; 66; 68
    }

    [Fact]
    public void StepsStopAtTheEnds()
    {
        var vm = InClimate();
        vm.StepYearCommand.Execute(1);
        vm.StepYearCommand.Execute(1);
        Assert.Equal(2026, vm.SelectedYear);
        vm.SelectedYear = 1880;
        vm.StepYearCommand.Execute(-1);
        Assert.Equal(1880, vm.SelectedYear);
    }

    [Fact]
    public void ARecordWithYearsMissingGoesToTheNearestAndPlaysThrough()
    {
        // The offline sample has 1880, 1881, 2025 and 2026 only.
        var vm = InClimate(new ClimateRecord(ClimateTestRecords.SampleYears, DateTime.UtcNow));
        vm.SelectedYear = 1890;
        Assert.Equal(1881, vm.SelectedYear);
        vm.SelectedYear = 2000;
        Assert.Equal(2025, vm.SelectedYear);
        vm.StepYearCommand.Execute(-1);
        Assert.Equal(1881, vm.SelectedYear);
        vm.PlayYearsCommand.Execute(null);
        Years(vm, 100);
        Assert.Equal(1881, vm.SelectedYear);
        Years(vm, 44.5);
        Assert.Equal((true, 2025), (vm.IsPlayingYears, vm.SelectedYear));
    }

    [Fact]
    public void WithNoRecordNothingCanBePressed()
    {
        var vm = new TemperatureViewModel { IsOn = true, View = TemperatureView.Climate };
        Assert.False(vm.HasRecord);
        Assert.Equal(("", "", ""), (vm.YearLabel, vm.YearNumber, vm.GlobalMeanText));
        Assert.False(vm.PlayYearsCommand.CanExecute(null));
        Assert.False(vm.StepYearCommand.CanExecute(1));
        Assert.Empty(vm.GraphPoints);
        vm.SelectedYear = 1950;
        vm.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(vm.ShownYear);
        bool told = false;
        vm.PlayYearsCommand.CanExecuteChanged += (_, _) => told = true;
        vm.Record = ClimateTestRecords.Full;
        Assert.True(told && vm.PlayYearsCommand.CanExecute(null) && vm.StepYearCommand.CanExecute(1));
    }

    [Fact]
    public void TheWordsForAYear()
    {
        var vm = InClimate();
        Assert.Equal("2025", vm.YearLabel);
        Assert.Equal(("2025", ""), (vm.YearNumber, vm.YearNote));
        Assert.Equal("+2.1 °F (+1.2 °C) vs. 1951–1980 average", vm.GlobalMeanText);
        Assert.Equal("NASA GISTEMP v4. Color spreads up to 1,200 km from each station. Air over land and sea ice, surface water over open sea. "
            + "NASA may revise recent months.", vm.SourceText);
        vm.SelectedYear = 2026;
        Assert.Equal("2026 so far (Jan–Nov)", vm.YearLabel);
        Assert.Equal(("2026", "so far (Jan–Nov)"), (vm.YearNumber, vm.YearNote));
        vm.Record = new ClimateRecord([ClimateTestRecords.SampleYears[0] with { GlobalMeanC = null }], DateTime.UtcNow);
        Assert.Equal("No global average yet", vm.GlobalMeanText);
        vm.View = TemperatureView.Now;
        Assert.Equal("NOAA GFS weather model, not thermometer readings", vm.SourceText);
    }

    [Fact]
    public void TheReadingNamesTheDifferenceTheYearAndThePlace()
    {
        var (y1880, y2025, y2026) = (ClimateTestRecords.SampleYears[0], ClimateTestRecords.SampleYears[2], ClimateTestRecords.SampleYears[3]);
        Assert.Equal("+2.3 °F (+1.3 °C) vs. 1951–1980 · 2025 · 52.0°N 3.0°W", TemperatureViewModel.ClimateReading(1.3, y2025, new GeoPosition(52, -3)));
        Assert.Equal("No data · 1880 · 80.0°N 100.0°W", TemperatureViewModel.ClimateReading(double.NaN, y1880, new GeoPosition(80, -100)));
        Assert.Equal("−1.8 °F (−1.0 °C) vs. 1951–1980 · 2026 so far (Jan–Nov) · 52.0°N 3.0°W",
            TemperatureViewModel.ClimateReading(-1, y2026, new GeoPosition(52, -3)));
    }

    [Fact]
    public void TheGraphHasOnePointAYearFromNasasTable()
    {
        var points = InClimate().GraphPoints;
        Assert.Equal(Enumerable.Range(1880, 147), points.Select(p => p.Year));
        Assert.Equal((-0.17, 1.28, 1.19), (points[0].Celsius, points[^3].Celsius, points[^2].Celsius));
        Assert.Equal(2026, Assert.Single(points, p => p.IsPartial).Year);
        Assert.InRange(points[^1].Celsius, 1.30, 1.32);   // the mean of the table's eleven months

        // A year with no average has no point, rather than a zero.
        var vm = InClimate(new ClimateRecord([.. ClimateTestRecords.SampleYears.Select(y => y.Year == 1881 ? y with { GlobalMeanC = null } : y)], DateTime.UtcNow));
        Assert.Equal([1880, 2025, 2026], vm.GraphPoints.Select(p => p.Year));
    }

    [Fact]
    public void TheClimateLegendIsTheClimateScaleWithSignsAndAverageInTheMiddle()
    {
        var vm = InClimate();
        Assert.Same(ColorLegend.Climate, vm.Legend);
        var ticks = ColorLegend.Climate.Ticks;
        Assert.Equal(("−7.2", "−4", 0.0), (ticks[0].Fahrenheit, ticks[0].Celsius, ticks[0].X));
        Assert.Equal(("+7.2", "+4", ColorLegend.BarWidth), (ticks[^1].Fahrenheit, ticks[^1].Celsius, ticks[^1].X));
        var middle = Assert.Single(ticks, t => t.Value == 0);
        Assert.Equal(("0", "average", ColorLegend.BarWidth / 2), (middle.Fahrenheit, middle.Celsius, middle.X));
        Assert.Contains(ticks, t => (t.Fahrenheit, t.Celsius) == ("+3.6", "+2"));   // ×1.8 only
        foreach (var tick in ticks)
        {
            var stop = Assert.Single(ColorLegend.Climate.Brush.GradientStops, s => Math.Abs(s.Offset - tick.X / ColorLegend.BarWidth) < 1e-9);
            uint c = ColorScale.Climate.Argb(tick.Value);
            Assert.Equal(Color.FromArgb(255, (byte)(c >> 16), (byte)(c >> 8), (byte)c), stop.Color);
        }
        vm.View = TemperatureView.Now;
        Assert.Same(ColorLegend.Now, vm.Legend);
    }

    // ---------------------------------------------------------------- the main view model

    [Fact]
    public void ClimatePausesTheReplayClearsTheSelectionStopsLightningAndSavesNothing()
    {
        var clock = new TestClock(new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc));
        var store = new FakeSettingsStore();
        var vm = new MainViewModel(clock, store);
        vm.Layers.ShowTemperature = true;
        vm.Layers.ShowLightning = true;
        Assert.True(vm.WantsLightning);
        var settings = store.Load();
        int saves = store.SaveCount;
        vm.Selection.Select(new Earthquake("q1", clock.UtcNow, new GeoPosition(0, 0), "M6", null, 6, 10, "", clock.UtcNow));

        // Live: it stays live.
        vm.Temperature.View = TemperatureView.Climate;
        Assert.False(vm.WantsLightning);
        Assert.False(vm.Selection.IsOpen);
        Assert.Null(vm.Selection.Selected);
        clock.UtcNow = clock.UtcNow.AddMinutes(5);
        vm.Tick();
        vm.Temperature.View = TemperatureView.Now;
        Assert.True(vm.Timeline.IsLive);
        Assert.Equal(clock.UtcNow, vm.DisplayTimeUtc);
        Assert.True(vm.WantsLightning);

        // A playing replay: paused, and still at that time however long Climate was open.
        vm.Timeline.ReplayAt(clock.UtcNow.AddDays(-2));
        Assert.False(vm.WantsLightning);
        vm.Timeline.TogglePlayCommand.Execute(null);
        var at = vm.DisplayTimeUtc;
        vm.Temperature.View = TemperatureView.Climate;
        Assert.False(vm.Timeline.IsPlaying);
        for (int i = 0; i < 100; i++) { clock.UtcNow = clock.UtcNow.AddSeconds(1); vm.Tick(); }
        vm.Layers.ShowTemperature = false;   // switching off is the other way out
        Assert.Equal((at, false, false), (vm.DisplayTimeUtc, vm.Timeline.IsPlaying, vm.Timeline.IsLive));
        vm.Timeline.GoLiveCommand.Execute(null);
        Assert.True(vm.WantsLightning);
        vm.Layers.ShowLightning = false;
        Assert.False(vm.WantsLightning);

        vm.Layers.ShowLightning = true;
        vm.Layers.ShowTemperature = true;
        Assert.Equal(TemperatureView.Now, vm.Temperature.View);
        Assert.Equal(settings, store.Load());
        Assert.Equal(saves + 4, store.SaveCount);   // the four switches flipped here, and nothing by the view
    }
}
