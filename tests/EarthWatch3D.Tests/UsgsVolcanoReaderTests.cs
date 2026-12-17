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

    [Fact]
    public void AnAlertWithoutAVolcanoNumberIsSkippedAndLogged()
    {
        const string json = """
            [{"volcano_name":"Nowhere","sent_utc":"2026-12-11 20:56:26","color_code":"ORANGE","alert_level":"WATCH"},
             {"volcano_name":"Great Sitkin","vnum":"311120","sent_utc":"2026-12-11 20:56:26","color_code":"ORANGE","alert_level":"WATCH"}]
            """;
        var log = new RecordingLog();
        var alerts = UsgsVolcanoReader.Read(Text(json), log);
        Assert.Equal(311120, Assert.Single(alerts).Vnum);
        Assert.Contains(log.Warnings, w => w.Contains("Nowhere"));
    }
}
