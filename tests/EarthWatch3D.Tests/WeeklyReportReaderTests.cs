using System.IO;
using System.Text;
using EarthWatch3D.Core.Volcanoes;

namespace EarthWatch3D.Tests;

public sealed class WeeklyReportReaderTests
{
    private static string Sample(string f) => Path.Combine(AppContext.BaseDirectory, "Samples", f);
    private static readonly Encoding Latin1 = Encoding.Latin1;

    private static WeeklyReport? ReadSample(RecordingLog log, Func<string, string>? change = null)
    {
        var text = Latin1.GetString(File.ReadAllBytes(Sample("gvp_weekly_rss.xml")));
        if (change is not null) text = change(text);
        return WeeklyReportReader.Read(new MemoryStream(Latin1.GetBytes(text)), log);
    }

    [Fact]
    public void TheSampleHas23VolcanoesFromOneWeek()
    {
        using var s = File.OpenRead(Sample("gvp_weekly_rss.xml"));
        var r = WeeklyReportReader.Read(s, new RecordingLog())!;
        Assert.Equal(new DateOnly(2026, 11, 26), r.From);
        Assert.Equal(new DateOnly(2026, 12, 2), r.To);
        Assert.Equal(new DateTime(2026, 12, 2, 8, 8, 7, DateTimeKind.Utc), r.PublishedUtc);
        Assert.Equal(DateTimeKind.Utc, r.PublishedUtc.Kind);
        Assert.Equal(23, r.Items.Count);
    }

    [Fact]
    public void AnItemHasItsNameCountryKindNumberAndPlace()
    {
        var r = ReadSample(new RecordingLog())!;
        var aira = r.Items.Single(i => i.Name == "Aira");
        Assert.Equal("Japan", aira.Country);
        Assert.Equal(EruptionKind.Continuing, aira.Kind);
        Assert.Equal(282080, aira.Vnum);
        Assert.NotNull(aira.Position);
        Assert.Equal(31.5772, aira.Position!.Value.LatitudeDeg, 4);
        Assert.Equal(130.6589, aira.Position.Value.LongitudeDeg, 4);
        var pelorus = r.Items.Single(i => i.Name == "Pelorus Reef");
        Assert.Equal(EruptionKind.New, pelorus.Kind);
        Assert.Equal(243018, pelorus.Vnum);
    }

    [Fact]
    public void TheSummaryIsPlainTextAsSent()
    {
        var aira = ReadSample(new RecordingLog())!.Items.Single(i => i.Name == "Aira");
        Assert.Contains("Aira Caldera?s Sakurajima volcano", aira.Summary);
        Assert.DoesNotContain("<", aira.Summary);
        Assert.DoesNotContain("&lt;", aira.Summary);
        Assert.Contains("\n\n", aira.Summary);
        Assert.Equal(2, aira.Summary.Split("\n\n").Length);
        Assert.EndsWith("Source: Japan Meteorological Agency (JMA)", aira.Summary);
    }

    [Fact]
    public void AccentsAreRead()
    {
        var r = ReadSample(new RecordingLog())!;
        Assert.Contains(r.Items, i => i.Summary.Contains("Nevados de Chillán"));
    }

    [Theory]
    [InlineData("26 November-2 December 2026", 2026, 11, 26, 2026, 12, 2)]
    [InlineData("3-9 December 2026", 2026, 12, 3, 2026, 12, 9)]
    [InlineData("29 December 2026-4 January 2027", 2026, 12, 29, 2027, 1, 4)]
    [InlineData("29 December-4 January 2027", 2026, 12, 29, 2027, 1, 4)]
    public void ParseRangeReadsMonthAndYearCrossings(string text, int y1, int m1, int d1, int y2, int m2, int d2)
    {
        var r = WeeklyReportReader.ParseRange(text);
        Assert.Equal((new DateOnly(y1, m1, d1), new DateOnly(y2, m2, d2)), r);
    }

    [Theory]
    [InlineData("next week")]
    [InlineData("")]
    [InlineData("9-3 December 2026")]
    [InlineData("29 December-4 December 2027")]
    [InlineData("1 January-30 January 2027")]
    public void ParseRangeGivesNullForOtherText(string text) => Assert.Null(WeeklyReportReader.ParseRange(text));

    [Fact]
    public void AnUnreadableItemIsSkippedAndLogged()
    {
        var log = new RecordingLog();
        var r = ReadSample(log, t => t.Replace(
            "Aira (Japan) - Report for 26 November-2 December 2026 - Continuing Eruptive Activity", "Something else"))!;
        Assert.Equal(22, r.Items.Count);
        Assert.Single(log.Warnings);
    }

    [Fact]
    public void ItemsFromAnotherWeekAreLeftOut()
    {
        var log = new RecordingLog();
        var r = ReadSample(log, t => t.Replace(
            "Aira (Japan) - Report for 26 November-2 December 2026", "Aira (Japan) - Report for 19-25 November 2026"))!;
        Assert.Equal(22, r.Items.Count);
        Assert.DoesNotContain(r.Items, i => i.Name == "Aira");
        Assert.Single(log.Warnings);
    }

    [Fact]
    public void NoReadableItemGivesNull()
    {
        var xml = "<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><rss><channel><title>x</title></channel></rss>";
        Assert.Null(WeeklyReportReader.Read(new MemoryStream(Latin1.GetBytes(xml)), new RecordingLog()));
    }

    private static string Item(string title, string vnum, string description, string? pubDate = null) =>
        $"<item><title>{title}</title><description>{description}</description><guid>https://volcano.si.edu/reports_weekly.cfm#vn_{vnum}</guid>"
        + (pubDate is null ? "" : $"<pubDate>{pubDate}</pubDate>") + "</item>";

    private static WeeklyReport? ReadItems(RecordingLog log, params string[] items) =>
        WeeklyReportReader.Read(new MemoryStream(Latin1.GetBytes(
            "<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><rss><channel><title>x</title>" + string.Concat(items) + "</channel></rss>")), log);

    [Fact]
    public void ALineBreakInTheSummaryIsKeptAsOne()
    {
        var r = ReadItems(new RecordingLog(), Item("Aira (Japan) - Report for 26 November-2 December 2026 - Continuing Eruptive Activity", "282080",
            "&lt;p&gt;First line&lt;br&gt;second&lt;BR/&gt;third&lt;br /&gt;fourth&lt;/p&gt;&lt;p&gt;Source: JMA&lt;/p&gt;"))!;
        Assert.Equal("First line\nsecond\nthird\nfourth\n\nSource: JMA", Assert.Single(r.Items).Summary);
    }

    [Fact]
    public void PublishedIsTheNewestOfTheItemsKept()
    {
        var log = new RecordingLog();
        var r = ReadItems(log,
            Item("Aira (Japan) - Report for 26 November-2 December 2026 - Continuing Eruptive Activity", "282080", "a", "Wed, 02 Dec 2026 04:08:07 -0500"),
            Item("Etna (Italy) - Report for 26 November-2 December 2026 - Continuing Eruptive Activity", "211060", "b", "Wed, 02 Dec 2026 05:00:00 -0500"),
            Item("Kilauea (United States) - Report for 3-9 December 2026 - Continuing Eruptive Activity", "332010", "c", "Wed, 09 Dec 2026 04:00:00 -0500"))!;
        Assert.Equal(2, r.Items.Count);
        Assert.Equal(new DateOnly(2026, 12, 2), r.To);
        Assert.Equal(new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc), r.PublishedUtc);   // not the left-out item's 9 Dec
    }
}
