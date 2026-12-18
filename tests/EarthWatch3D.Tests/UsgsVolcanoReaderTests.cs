using System.IO;
using System.Text;
using EarthWatch3D.Core.Volcanoes;

namespace EarthWatch3D.Tests;

public sealed class UsgsVolcanoReaderTests
{
    private static string Sample(string f) => Path.Combine(AppContext.BaseDirectory, "Samples", f);
    private static MemoryStream Text(string t) => new(Encoding.UTF8.GetBytes(t));

    [Fact]
    public void TheSampleHasThreeAlerts()
    {
        using var s = File.OpenRead(Sample("usgs_volcano_elevated.json"));
        var alerts = UsgsVolcanoReader.Read(s, new RecordingLog());
        Assert.Equal(3, alerts.Count);

        var sitkin = alerts.Single(a => a.Vnum == 311120);
        Assert.Equal("Great Sitkin", sitkin.Name);
        Assert.Equal("WATCH", sitkin.AlertLevel);
        Assert.Equal("ORANGE", sitkin.ColorCode);
        Assert.Equal(new DateTime(2026, 12, 11, 20, 56, 26, DateTimeKind.Utc), sitkin.NoticeSentUtc);
        Assert.Equal(DateTimeKind.Utc, sitkin.NoticeSentUtc.Kind);
        Assert.NotNull(sitkin.NoticeUrl);
        Assert.StartsWith("https://volcanoes.usgs.gov/", sitkin.NoticeUrl!.AbsoluteUri);

        var kilauea = alerts.Single(a => a.Vnum == 332010);
        Assert.Equal("ADVISORY", kilauea.AlertLevel);
        Assert.Equal("YELLOW", kilauea.ColorCode);
        Assert.Equal(new DateTime(2026, 12, 16, 20, 12, 35, DateTimeKind.Utc), kilauea.NoticeSentUtc);

        var ahyi = alerts.Single(a => a.Vnum == 284141);
        Assert.Equal("Ahyi Seamount", ahyi.Name);
        Assert.Equal("ADVISORY", ahyi.AlertLevel);
        Assert.Equal("YELLOW", ahyi.ColorCode);
        Assert.All(alerts, a => Assert.NotNull(a.NoticeUrl));
    }

    [Fact]
    public void AnEmptyArrayIsNoAlerts() =>
        Assert.Empty(UsgsVolcanoReader.Read(Text("[]"), new RecordingLog()));

    [Theory]
    [InlineData("{}")]
    [InlineData("<html>")]
    public void NotAnArrayIsAFormatError(string text) =>
        Assert.Throws<FormatException>(() => UsgsVolcanoReader.Read(Text(text), new RecordingLog()));

    private const string Good =
        """{"volcano_name":"Great Sitkin","vnum":"311120","sent_utc":"2026-12-11 20:56:26","color_code":"ORANGE","alert_level":"WATCH"}""";

    [Fact]
    public void AVolcanoNumberSentAsANumberIsRead()
    {
        const string json = """[{"volcano_name":"Great Sitkin","vnum":311120,"sent_utc":"2026-12-11 20:56:26","color_code":"ORANGE","alert_level":"WATCH"}]""";
        var a = Assert.Single(UsgsVolcanoReader.Read(Text(json), new RecordingLog()));
        Assert.Equal(311120, a.Vnum);
        Assert.Equal("WATCH", a.AlertLevel);
    }

    [Theory]
    [InlineData("2026-12-11 20:56:26")]
    [InlineData("2026-12-11T20:56:26")]
    [InlineData("2026-12-11T20:56:26Z")]
    [InlineData("2026-12-11 20:56:26Z")]
    [InlineData("2026-12-11T20:56:26.000Z")]
    [InlineData("2026-12-11T20:56:26+00:00")]
    [InlineData("2026-12-11T21:56:26+01:00")]
    [InlineData("2026-12-11T12:56:26-08:00")]
    public void NoticeTimesInIsoFormAreReadAsUtc(string sent)
    {
        var json = $$"""[{"volcano_name":"Great Sitkin","vnum":"311120","sent_utc":"{{sent}}","color_code":"ORANGE","alert_level":"WATCH"}]""";
        var a = Assert.Single(UsgsVolcanoReader.Read(Text(json), new RecordingLog()));
        Assert.Equal(new DateTime(2026, 12, 11, 20, 56, 26, DateTimeKind.Utc), a.NoticeSentUtc);
        Assert.Equal(DateTimeKind.Utc, a.NoticeSentUtc.Kind);
    }

    // A list we cannot fully read must be a failed check (the card then says "as of ... could not check since"), never
    // "No US volcano above normal" or a quiet under-count.
    [Theory]
    [InlineData("""[{"volcano_name":"Nowhere","sent_utc":"2026-12-11 20:56:26","color_code":"ORANGE","alert_level":"WATCH"}]""")]
    [InlineData("""[{"volcano_name":"Nowhere","vnum":"abc","sent_utc":"2026-12-11 20:56:26"}]""")]
    [InlineData("""[{"volcano_name":"Nowhere","vnum":311120.5,"sent_utc":"2026-12-11 20:56:26"}]""")]
    [InlineData("""[{"volcano_name":"Nowhere","vnum":"311120","sent_utc":"yesterday"}]""")]
    [InlineData("""[{"volcano_name":"Nowhere","vnum":"311120"}]""")]
    [InlineData("""[1]""")]
    [InlineData("""[null]""")]
    public void AListWhoseEntriesCannotBeReadIsAFormatError(string json) =>
        Assert.Throws<FormatException>(() => UsgsVolcanoReader.Read(Text(json), new RecordingLog()));

    [Fact]
    public void OneUnreadableEntryAmongGoodOnesIsAFormatError()
    {
        var json = "[" + Good + """,{"volcano_name":"Nowhere","sent_utc":"2026-12-11 20:56:26","color_code":"ORANGE","alert_level":"WATCH"}]""";
        var e = Assert.Throws<FormatException>(() => UsgsVolcanoReader.Read(Text(json), new RecordingLog()));
        Assert.Contains("Nowhere", e.Message);
    }

    [Fact]
    public void AnEntryWithoutALevelIsReadAndNoted()
    {
        const string json = """[{"volcano_name":"Great Sitkin","vnum":"311120","sent_utc":"2026-12-11 20:56:26"}]""";
        var log = new RecordingLog();
        var a = Assert.Single(UsgsVolcanoReader.Read(Text(json), log));
        Assert.Equal("", a.AlertLevel);
        Assert.Equal("level not given", VolcanoText.AlertLevel(a));
        Assert.Contains(log.Warnings, w => w.Contains("Great Sitkin"));

        var sample = new RecordingLog();
        using var s = File.OpenRead(Sample("usgs_volcano_elevated.json"));
        UsgsVolcanoReader.Read(s, sample);
        Assert.Empty(sample.Warnings);
    }
}
