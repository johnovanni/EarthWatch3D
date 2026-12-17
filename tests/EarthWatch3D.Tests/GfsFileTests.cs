using EarthWatch3D.Core.Temperature.Gfs;

namespace EarthWatch3D.Tests;

public sealed class GfsFileTests
{
    private static DateTime Utc(int y, int mo, int d, int h, int mi = 0, int s = 0) => new(y, mo, d, h, mi, s, DateTimeKind.Utc);

    private static string Describe(IEnumerable<GfsFile> files) =>
        string.Join(", ", files.Select(f => $"{f.RunUtc:dd HH}Z f{f.LeadHours:000}"));

    [Fact]
    public void RunTooOldForTheHourIsLeftOut()
    {
        // 18Z is too young (1 h 20 min); 06Z would be 13 hours ahead of its run.
        Assert.Equal("15 12Z f007", Describe(GfsFile.Candidates(Utc(2026, 12, 15, 19), Utc(2026, 12, 15, 19, 20))));
    }

    [Fact]
    public void RunYoungerThanThreeHoursIsSkippedAndExactlyThreeIsKept()
    {
        Assert.Equal("15 12Z f008", Describe(GfsFile.Candidates(Utc(2026, 12, 15, 20), Utc(2026, 12, 15, 20, 59, 59))));
        Assert.Equal("15 18Z f002, 15 12Z f008", Describe(GfsFile.Candidates(Utc(2026, 12, 15, 20), Utc(2026, 12, 15, 21))));
    }

    [Fact]
    public void AnHourADayAgoHasThreeRunsNewestFirst()
    {
        Assert.Equal("14 12Z f000, 14 06Z f006, 14 00Z f012",
            Describe(GfsFile.Candidates(Utc(2026, 12, 14, 12), Utc(2026, 12, 15, 19, 20))));
    }

    [Fact]
    public void MidnightCrossesToTheDayBefore()
    {
        Assert.Equal("15 00Z f000, 14 18Z f006, 14 12Z f012",
            Describe(GfsFile.Candidates(Utc(2026, 12, 15, 0), Utc(2026, 12, 15, 19, 20))));
    }

    [Fact]
    public void UrlsMatchTheArchiveLayout()
    {
        var f = GfsFile.Candidates(Utc(2026, 12, 15, 19), Utc(2026, 12, 15, 19, 20)).Single();
        Assert.Equal("https://noaa-gfs-bdp-pds.s3.amazonaws.com/gfs.20261215/12/atmos/gfs.t12z.pgrb2.0p25.f007", f.Data.ToString());
        Assert.Equal(f.Data + ".idx", f.Index.ToString());
    }

    private const string Index =
        "579:410000000:d=2026121512:DPT:2 m above ground:7 hour fcst:\n" +
        "580:414621548:d=2026121512:TMP:2 m above ground:anl:\n" +
        "581:418580401:d=2026121512:TMP:2 m above ground:7 hour fcst:\n" +
        "584:418395145:d=2026121512:APTMP:2 m above ground:anl:\n";

    [Fact]
    public void FindTemperatureTakesTmpAndTheNextOffsetMinusOne()
    {
        // The first TMP 2 m line; APTMP is not it.
        Assert.Equal((414621548L, 418580400L), GfsFile.FindTemperature(Index));
    }

    [Fact]
    public void FindTemperatureSkipsAptmpAndTmpAtOtherLevels()
    {
        var text = "1:0:d=2026121512:APTMP:2 m above ground:anl:\n2:100:d=2026121512:TMP:10 m above ground:anl:\n" +
                   "3:200:d=2026121512:TMP:2 m above ground:3 hour fcst:\n4:300:d=2026121512:RH:2 m above ground:3 hour fcst:\n";
        Assert.Equal((200L, 299L), GfsFile.FindTemperature(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1:0:d=2026121512:APTMP:2 m above ground:anl:\n2:100:d=2026121512:RH:2 m above ground:anl:\n")]
    [InlineData("1:0:d=2026121512:TMP:2 m above ground:anl:\n")]                         // last line: no end
    [InlineData("1:0:d=2026121512:TMP:2 m above ground:anl:\n2:x:d=2026121512:RH:2 m above ground:anl:\n")]
    [InlineData("1:500:d=2026121512:TMP:2 m above ground:anl:\n2:500:d=2026121512:RH:2 m above ground:anl:\n")]   // empty record
    public void FindTemperatureThrowsWhenItCannotBeSure(string text)
    {
        Assert.Throws<FormatException>(() => GfsFile.FindTemperature(text));
    }

    [Theory]
    [InlineData(18, 29, 59, 18, 0, 0)]
    [InlineData(18, 30, 0, 19, 0, 0)]
    public void NearestHourRoundsHalfUp(int h, int mi, int s, int eh, int emi, int es)
    {
        Assert.Equal(Utc(2026, 12, 15, eh, emi, es), GfsFile.NearestHour(Utc(2026, 12, 15, h, mi, s)));
    }

    [Fact]
    public void NearestHourCrossesMidnight()
    {
        var r = GfsFile.NearestHour(Utc(2026, 12, 15, 23, 45));
        Assert.Equal(Utc(2026, 12, 16, 0), r);
        Assert.Equal(DateTimeKind.Utc, r.Kind);
    }
}
