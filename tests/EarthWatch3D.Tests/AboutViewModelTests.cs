using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using EarthWatch3D.App.Services;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.Core;
using GlobeCore.Wpf.Services;

namespace EarthWatch3D.Tests;

internal sealed class RecordingLinkOpener : ILinkOpener
{
    public List<string> Opened { get; } = [];
    public Exception? Throw { get; init; }
    public void Open(string target)
    {
        if (Throw is not null) throw Throw;
        Opened.Add(target);
    }
}

public class AboutViewModelTests
{
    private static AboutViewModel Make(ILinkOpener? opener = null, bool mtg = false, string folder = @"C:\data") =>
        new(opener ?? new RecordingLinkOpener(), folder, mtg);

    [Fact]
    public void CreditsNameEveryRequiredSource()
    {
        var text = string.Join("\n", Make().Credits.Select(c => c.Name + " " + c.Text));
        foreach (var needle in new[]
                 {
                     "USGS", "National Hurricane Center", "National Weather Service", "GOES", "GDACS", "EONET", "GIBS",
                     "Blue Marble", "Natural Earth", "Peter Bird (2003), PB2002; GIS conversion by Hugo Ahlenius, Nordpil", "ODC-By 1.0",
                 })
            Assert.Contains(needle, text);
    }

    [Theory]
    [InlineData("Smithsonian / USGS", "Weekly Volcanic Activity Report, Smithsonian Institution and US Geological Survey", "https://volcano.si.edu/reports_weekly.cfm")]
    [InlineData("USGS Volcano Hazards", "Volcano alerts: US Geological Survey Volcano Hazards Program (public domain)", "https://www.usgs.gov/programs/VHP")]
    [InlineData("Global Volcanism Program", null, "https://volcano.si.edu/")]
    public void TheVolcanoSourcesAreCredited(string name, string? text, string url)
    {
        var credit = Assert.Single(Make().Credits, c => c.Name == name);
        Assert.Equal(text ?? EarthWatch3D.Core.Volcanoes.VolcanoList.Bundled.Citation, credit.Text);
        Assert.Equal(url, credit.Url);
    }

    [Fact]
    public void TheTemperatureModelIsCredited()
    {
        var credit = Assert.Single(Make().Credits, c => c.Text == "Air temperature: NOAA/NCEP Global Forecast System (GFS)");
        Assert.Equal("https://registry.opendata.aws/noaa-gfs-bdp-pds/", credit.Url);
    }

    private static string NasaText(AboutViewModel vm) => Assert.Single(vm.Credits, c => c.Text.StartsWith("GISTEMP Team,")).Text;

    [Fact]
    public async Task NasaIsCreditedAsItAsksWithTheDateOfTheSavedDownload()
    {
        var vm = new AboutViewModel(new RecordingLinkOpener(), @"C:\data", false, () => new DateTime(2026, 12, 9, 23, 30, 0, DateTimeKind.Utc));
        await vm.ClimateDateLoaded;
        Assert.Equal("GISTEMP Team, 2026: GISS Surface Temperature Analysis (GISTEMP), version 4. NASA Goddard Institute for Space Studies. "
                     + "Dataset accessed 2026-12-09 at https://data.giss.nasa.gov/gistemp/.", NasaText(vm));
        var credit = Assert.Single(vm.Credits, c => c.Text.StartsWith("GISTEMP Team,"));
        Assert.Equal("https://data.giss.nasa.gov/gistemp/", credit.Url);
    }

    [Fact]
    public async Task TheTeamYearIsTheYearOfTheDownload()
    {
        var vm = new AboutViewModel(new RecordingLinkOpener(), @"C:\data", false, () => new DateTime(2027, 1, 2, 3, 0, 0, DateTimeKind.Utc));
        await vm.ClimateDateLoaded;
        Assert.StartsWith("GISTEMP Team, 2027: ", NasaText(vm));
        Assert.Contains("Dataset accessed 2027-01-02 at ", NasaText(vm));
    }

    [Fact]
    public async Task WithoutASavedDownloadTheAccessedPartIsLeftOut()
    {
        foreach (var vm in new[]
                 {
                     Make(),   // no way to ask
                     new AboutViewModel(new RecordingLinkOpener(), @"C:\data", false, () => null),   // nothing saved
                     new AboutViewModel(new RecordingLinkOpener(), @"C:\data", false, () => throw new IOException("held")),   // cannot be read
                 })
        {
            await vm.ClimateDateLoaded;
            var text = NasaText(vm);
            Assert.StartsWith($"GISTEMP Team, {DateTime.UtcNow.Year}: GISS Surface Temperature Analysis (GISTEMP), version 4. NASA Goddard Institute for Space Studies. ", text);
            Assert.DoesNotContain("accessed", text);
            Assert.EndsWith("https://data.giss.nasa.gov/gistemp/.", text);
        }
    }

    [Fact]
    public async Task TheDateIsReadOffTheCallingThreadAndTheCreditsAreAnnouncedWhenItArrives()
    {
        var gate = new ManualResetEventSlim();
        int? readOn = null;
        var vm = new AboutViewModel(new RecordingLinkOpener(), @"C:\data", false, () =>
        {
            readOn = Environment.CurrentManagedThreadId;
            gate.Wait(TimeSpan.FromSeconds(10));
            return new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc);
        });
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // The constructor has returned while the read is still waiting: the window can open without it.
        Assert.False(vm.ClimateDateLoaded.IsCompleted);
        Assert.DoesNotContain("accessed", NasaText(vm));
        gate.Set();
        await vm.ClimateDateLoaded;
        Assert.NotEqual(Environment.CurrentManagedThreadId, readOn);
        Assert.Contains("Dataset accessed 2026-12-09", NasaText(vm));
        Assert.Contains(nameof(AboutViewModel.Credits), changed);
    }

    [Fact]
    public void LenssenEtAlIsCreditedWithItsDoi()
    {
        var credit = Assert.Single(Make().Credits, c => c.Text.StartsWith("Lenssen, N., et al., 2024"));
        Assert.Equal("Lenssen, N., et al., 2024: A GISTEMPv4 observational uncertainty ensemble. J. Geophys. Res. Atmos., 129(17), e2023JD040179, doi:10.1029/2023JD040179",
            credit.Text);
        Assert.Equal("https://doi.org/10.1029/2023JD040179", credit.Url);
    }

    [Fact]
    public void TheAppAsBuiltCreditsEumetsat()
    {
        var vm = new AboutViewModel(new RecordingLinkOpener(), @"C:\data");
        var credit = Assert.Single(vm.Credits, c => (c.Name + c.Text).Contains("EUMETSAT"));
        Assert.Contains("Contains EUMETSAT data", credit.Text);
    }

    [Fact]
    public void EumetsatCreditOnlyWhenMtgIsAvailable()
    {
        Assert.DoesNotContain(Make(mtg: false).Credits, c => (c.Name + c.Text).Contains("EUMETSAT"));
        var with = Make(mtg: true).Credits.Where(c => (c.Name + c.Text).Contains("EUMETSAT")).ToList();
        Assert.Single(with);
        Assert.Contains("Contains EUMETSAT data", with[0].Text);
    }

    [Fact]
    public void LicencesListTheShippedLibraries()
    {
        var l = Make().Licences;
        foreach (var name in new[] { "HelixToolkit.Wpf", "CommunityToolkit.Mvvm", "PureHDF", "WPF", ".NET" })
            Assert.Equal("MIT licence", Assert.Single(l, c => c.Name == name).Text);
    }

    [Fact]
    public void ShowsTheVersionAndFolder()
    {
        var vm = Make(folder: @"C:\x");
        Assert.Equal("Version " + AppInfo.Version, vm.Version);
        Assert.Equal(@"C:\x", vm.DataFolder);
    }

    [Fact]
    public void OpenLinkPassesTheUrl()
    {
        var opener = new RecordingLinkOpener();
        Make(opener).OpenLinkCommand.Execute("https://example.org/a");
        Assert.Equal(["https://example.org/a"], opener.Opened);
    }

    [Fact]
    public void LinkThatFailsToOpenShowsAMessage()
    {
        var vm = Make(new RecordingLinkOpener { Throw = new Win32Exception("no browser") });
        vm.OpenLinkCommand.Execute("https://example.org/a");
        Assert.NotNull(vm.Message);
        Assert.StartsWith("Could not open", vm.Message);
        Assert.Contains("https://example.org/a", vm.Message);
    }

    [Fact]
    public void DataFolderOpensThroughTheOpener()
    {
        var opener = new RecordingLinkOpener();
        Make(opener, folder: @"C:\data").OpenDataFolderCommand.Execute(null);
        Assert.Equal([@"C:\data"], opener.Opened);
    }

    [Fact]
    public void NoticesOpenThroughTheOpenerAndFailureShowsAMessage()
    {
        var opener = new RecordingLinkOpener();
        Make(opener).OpenNoticesCommand.Execute(null);
        Assert.EndsWith("THIRD-PARTY-NOTICES.txt", Assert.Single(opener.Opened));
        var vm = Make(new RecordingLinkOpener { Throw = new FileNotFoundException("gone") });
        vm.OpenNoticesCommand.Execute(null);
        Assert.StartsWith("Could not open", vm.Message);
    }

    [Fact]
    public void EveryCreditAndLicenceUrlIsHttp()
    {
        var vm = Make(mtg: true);
        foreach (var c in vm.Credits.Concat(vm.Licences))
            Assert.True(Uri.TryCreate(c.Url, UriKind.Absolute, out var u) && (u.Scheme is "http" or "https"), c.Url);
    }

    // These answer 403 to a program, whatever the page, though they open in a browser: NASA's site for the GIBS link, the publisher the DOI leads to,
    // and the Smithsonian's HTML pages (its RSS feed and web services answer normally).
    private static readonly string[] RefusesPrograms = ["www.earthdata.nasa.gov", "doi.org", "volcano.si.edu"];

    /// <summary>The link leads somewhere, as far as a program can tell.</summary>
    private static bool Answers(string url, HttpStatusCode status) =>
        (int)status is >= 200 and < 400 || (status == HttpStatusCode.Forbidden && RefusesPrograms.Contains(new Uri(url).Host));

    [Fact]
    public void OnlyTheSitesThatRefuseProgramsMayAnswer403()
    {
        var urls = Make(mtg: true).Credits.Select(c => c.Url).ToList();
        Assert.Equal(4, urls.Count(u => Answers(u, HttpStatusCode.Forbidden)));
        Assert.All(urls, u => Assert.True(Answers(u, HttpStatusCode.OK) && !Answers(u, HttpStatusCode.NotFound) && !Answers(u, 0)));
    }

    [Fact, Trait("Category", "Network")]
    public async Task CreditLinksAnswer()
    {
        var vm = Make(mtg: true);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        var bad = new List<string>();
        foreach (var c in vm.Credits.Concat(vm.Licences))
        {
            var status = await StatusAsync(http, c.Url);
            Console.WriteLine($"{(int)status} {c.Url}");
            if (!Answers(c.Url, status)) bad.Add($"{(int)status} {c.Url}");
        }
        Assert.True(bad.Count == 0, "Dead links: " + string.Join("; ", bad));
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient http, string url)
    {
        try
        {
            using var head = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, url), HttpCompletionOption.ResponseHeadersRead);
            if ((int)head.StatusCode is >= 200 and < 400) return head.StatusCode;
        }
        catch (HttpRequestException) { }
        catch (TaskCanceledException) { }
        try
        {
            using var get = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            return get.StatusCode;
        }
        catch (Exception) { return 0; }
    }
}
