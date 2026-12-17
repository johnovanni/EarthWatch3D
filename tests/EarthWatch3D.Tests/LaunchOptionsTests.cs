using EarthWatch3D.App.Diagnostics;

namespace EarthWatch3D.Tests;

public class LaunchOptionsTests
{
    [Fact]
    public void NoArgumentsMeansNoDiagnostics()
    {
        var o = LaunchOptions.Parse([]);
        Assert.Equal(new LaunchOptions(null, false, LaunchOptions.DefaultDelayMs), o);
        Assert.False(o.Any);
    }

    [Fact]
    public void ParsesSnapshotFaceSunAndDelay()
    {
        var o = LaunchOptions.Parse(["--face-sun", "--snapshot", @"C:\tmp\a b.png", "--delay-ms", "2500"]);
        Assert.Equal(new LaunchOptions(@"C:\tmp\a b.png", true, 2500), o);
        Assert.True(o.Any);
    }

    [Fact]
    public void IgnoresUnknownAndIncompleteArguments()
    {
        var o = LaunchOptions.Parse(["--whatever", "--delay-ms", "soon", "--snapshot"]);
        Assert.Equal(new LaunchOptions(null, false, LaunchOptions.DefaultDelayMs), o);
    }

    [Fact]
    public void ParsesSnapshotScenes()
    {
        var o = LaunchOptions.Parse(["--offline-samples", @"tests\Samples", "--snapshot-scenes", "s.json", "--snapshot-out", "out"]);
        Assert.Equal("s.json", o.SnapshotScenesFile);
        Assert.Equal("out", o.SnapshotOutDir);
        Assert.True(o.IsDiagnosticRun);
        Assert.Null(o.Error);
    }

    [Theory]
    [InlineData("--snapshot-scenes", "s.json")]
    [InlineData("--snapshot-out", "out")]
    public void SnapshotScenesAndSnapshotOutAreRejectedAlone(string option, string value)
    {
        var o = LaunchOptions.Parse(["--offline-samples", @"tests\Samples", option, value]);
        Assert.Equal("--snapshot-scenes and --snapshot-out go together: give both, or neither.", o.Error);
    }

    [Fact]
    public void BenchLightningWithACountIsABenchmarkRunToo()
    {
        var o = LaunchOptions.Parse(["--bench-lightning", "30000"]);
        Assert.True(o.Bench);
        Assert.True(o.IsDiagnosticRun);
        Assert.False(LaunchOptions.Parse(["--bench-lightning"]).IsDiagnosticRun);
        Assert.False(LaunchOptions.Parse(["--bench-lightning", "many"]).IsDiagnosticRun);
    }

    [Fact]
    public void BenchIsAFlagAndADiagnosticRun()
    {
        var o = LaunchOptions.Parse(["--bench"]);
        Assert.True(o.Bench);
        Assert.True(o.IsDiagnosticRun);
        Assert.False(o.Any);   // nothing for the snapshot diagnostic to do
        Assert.False(LaunchOptions.Parse([]).IsDiagnosticRun);
        Assert.False(LaunchOptions.Parse(["--layers", "plates"]).IsDiagnosticRun);
    }

    [Fact]
    public void ParsesSnapshotRecompose()
    {
        var o = LaunchOptions.Parse(["--snapshot", "x.png", "--snapshot-recompose"]);
        Assert.Equal(new LaunchOptions("x.png", false, LaunchOptions.DefaultDelayMs, SnapshotRecompose: true), o);
        Assert.False(LaunchOptions.Parse(["--snapshot", "x.png"]).SnapshotRecompose);
    }

    [Theory]
    [InlineData(@"C:\tmp\earth.png", "a", @"C:\tmp\earth-a.png")]
    [InlineData("shot", "b", "shot-b")]
    public void SuffixedPathGoesBeforeTheExtension(string path, string suffix, string expected) =>
        Assert.Equal(expected, LaunchOptions.WithSuffix(path, suffix));
}

public class LaunchOptionsOfflineTests
{
    [Fact]
    public void ParsesOfflineSamplesAndDisplayTime()
    {
        var o = LaunchOptions.Parse(["--offline-samples", @"tests\Samples", "--display-time", "2026-11-11T20:00:00Z"]);
        Assert.Null(o.Error);
        Assert.Equal(@"tests\Samples", o.OfflineSamplesDir);
        Assert.Equal(new DateTime(2026, 11, 11, 20, 0, 0, DateTimeKind.Utc), o.DisplayTimeUtc);
        Assert.Equal(DateTimeKind.Utc, o.DisplayTimeUtc!.Value.Kind);
    }

    [Theory]
    [InlineData("2026-11-11T20:00Z", 0)]
    [InlineData("2026-11-11T20:00:00.5Z", 500)]
    [InlineData("2026-11-11T21:00:00+01:00", 0)]
    public void AcceptsOtherIsoUtcForms(string text, int ms)
    {
        var o = LaunchOptions.Parse(["--display-time", text]);
        Assert.Null(o.Error);
        Assert.Equal(new DateTime(2026, 11, 11, 20, 0, 0, ms, DateTimeKind.Utc), o.DisplayTimeUtc);
        Assert.Equal(DateTimeKind.Utc, o.DisplayTimeUtc!.Value.Kind);
    }

    [Theory]
    [InlineData("2026-13-11T20:00:00Z")]
    [InlineData("yesterday")]
    [InlineData("2026-11-11T20:00:00")]   // no zone: local or UTC? Refused rather than guessed
    public void InvalidDisplayTimeIsAClearError(string text)
    {
        var o = LaunchOptions.Parse(["--display-time", text]);
        Assert.Null(o.DisplayTimeUtc);
        Assert.NotNull(o.Error);
        Assert.Contains("--display-time", o.Error);
        Assert.Contains(text, o.Error);
        Assert.Contains("2026-11-11T20:00:00Z", o.Error);   // shows the expected form
    }

    [Theory]
    [InlineData("--display-time")]
    [InlineData("--offline-samples")]
    [InlineData("--look-at")]
    public void MissingValueIsAnError(string option)
    {
        var o = LaunchOptions.Parse([option]);
        Assert.NotNull(o.Error);
        Assert.Contains(option, o.Error);
    }

    [Fact]
    public void ParsesLookAt()
    {
        var o = LaunchOptions.Parse(["--look-at", "10,-165"]);
        Assert.Null(o.Error);
        Assert.Equal(new AstroCore.Earth.GeoPosition(10, -165), o.LookAt);
        Assert.True(o.Any);
        Assert.Equal(new AstroCore.Earth.GeoPosition(-33.5, 151.25), LaunchOptions.Parse(["--look-at", "-33.5, 151.25"]).LookAt);
    }

    [Theory]
    [InlineData("10")]
    [InlineData("91,0")]
    [InlineData("0,181")]
    [InlineData("north,west")]
    public void InvalidLookAtIsAnError(string text)
    {
        var o = LaunchOptions.Parse(["--look-at", text]);
        Assert.Null(o.LookAt);
        Assert.NotNull(o.Error);
        Assert.Contains("--look-at", o.Error);
    }

    [Fact]
    public void ErrorsAreCollected()
    {
        var o = LaunchOptions.Parse(["--display-time", "soon", "--look-at", "x"]);
        Assert.Contains("--display-time", o.Error);
        Assert.Contains("--look-at", o.Error);
    }

    [Fact]
    public void ParsesLayersList()
    {
        var o = LaunchOptions.Parse(["--layers", "plates, Coastlines"]);
        Assert.Null(o.Error);
        Assert.Equal(["plates", "coastlines"], o.Layers);
        Assert.Equal(["lightning"], LaunchOptions.Parse(["--layers", "Lightning"]).Layers);
        Assert.Equal(["clouds"], LaunchOptions.Parse(["--layers", "clouds"]).Layers);
        Assert.Equal(["temperature", "coastlines"], LaunchOptions.Parse(["--layers", "temperature,coastlines"]).Layers);
        Assert.Equal(["coastlines"], LaunchOptions.Parse(["--layers", "boundaries"]).Layers);   // the button's name (EW-002)
        Assert.Null(LaunchOptions.Parse([]).Layers);
    }

    [Fact]
    public void UnknownLayerIsAnError()
    {
        var error = LaunchOptions.Parse(["--layers", "plates,mystery"]).Error;
        Assert.Contains("--layers", error);
        Assert.Contains("boundaries", error);   // the help names the alias too
    }

    [Fact]
    public void ParsesClimateYear()
    {
        var o = LaunchOptions.Parse(["--climate-year", "1880"]);
        Assert.Null(o.Error);
        Assert.Equal(1880, o.ClimateYear);
        Assert.Equal(DateTime.UtcNow.Year, LaunchOptions.Parse(["--climate-year", DateTime.UtcNow.Year.ToString()]).ClimateYear);
        Assert.Null(LaunchOptions.Parse([]).ClimateYear);
        Assert.Null(LaunchOptions.Parse(["--layers", "temperature"]).ClimateYear);
        // Like --layers it changes what is shown for this run, and nothing else: not a snapshot, not a run that must avoid dialogs.
        Assert.False(o.Any);
        Assert.False(o.IsDiagnosticRun);
        Assert.Equal(["plates"], LaunchOptions.Parse(["--climate-year", "1950", "--layers", "plates"]).Layers);
    }

    [Theory]
    [InlineData("1879")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("soon")]
    [InlineData("2025.5")]
    [InlineData("")]
    public void ABadClimateYearIsReportedLikeOtherBadOptions(string value)
    {
        var o = LaunchOptions.Parse(["--climate-year", value]);
        Assert.Null(o.ClimateYear);
        Assert.Contains("--climate-year", o.Error);
        Assert.Contains("1880", o.Error);
    }

    [Fact]
    public void AClimateYearAfterThisYearIsReportedAndSoIsAMissingValue()
    {
        var o = LaunchOptions.Parse(["--climate-year", (DateTime.UtcNow.Year + 1).ToString()]);
        Assert.Null(o.ClimateYear);
        Assert.Contains("--climate-year", o.Error);
        Assert.Contains(DateTime.UtcNow.Year.ToString(), o.Error);
        Assert.Contains("--climate-year needs a value", LaunchOptions.Parse(["--climate-year"]).Error);
        Assert.Contains("--climate-year needs a value", LaunchOptions.Parse(["--climate-year", "--layers", "plates"]).Error);
    }

    [Theory]
    [InlineData("about")]
    [InlineData("welcome")]
    public void ParsesDialog(string name)
    {
        var o = LaunchOptions.Parse(["--dialog", name]);
        Assert.Null(o.Error);
        Assert.Equal(name, o.Dialog);
        Assert.True(o.Any);
    }

    [Fact]
    public void UnknownDialogNamesTheAllowedValues()
    {
        var o = LaunchOptions.Parse(["--dialog", "nope"]);
        Assert.Null(o.Dialog);
        Assert.Contains("--dialog", o.Error);
        Assert.Contains("about", o.Error);
        Assert.Contains("welcome", o.Error);
        Assert.Null(LaunchOptions.Parse([]).Dialog);
    }
}
