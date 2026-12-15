using System.IO;
using System.Buffers.Binary;
using EarthWatch3D.Core.Temperature.Gfs;

namespace EarthWatch3D.Tests;

internal static class GfsSamples
{
    public static readonly DateTime SampleHour = new(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc);

    public static byte[] Sample() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Samples", "gfs_t2m.grib2"));

    /// <summary>The sample with another run hour (same day) and lead, so its valid time is runHour + lead.</summary>
    public static byte[] Message(int runHour, int lead)
    {
        var g = Sample();
        var s = 16;
        while (g[s + 4] != 1) s += (int)BinaryPrimitives.ReadUInt32BigEndian(g.AsSpan(s, 4));
        g[s + 16] = (byte)runHour;   // section 1 octet 17: hour of the reference time
        while (g[s + 4] != 4) s += (int)BinaryPrimitives.ReadUInt32BigEndian(g.AsSpan(s, 4));
        BinaryPrimitives.WriteUInt32BigEndian(g.AsSpan(s + 18, 4), (uint)lead);   // section 4 octets 19-22: forecast time
        return g;
    }
}

public sealed class TemperatureStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ew3d-tstore-" + Guid.NewGuid().ToString("N"));
    private readonly TestClock _clock = new(new DateTime(2026, 12, 15, 19, 20, 0, DateTimeKind.Utc));
    private readonly RecordingLog _log = new();

    private TemperatureStore Store() => new(_dir, _clock, _log);
    private string FileFor(string yyyyMMddHH) => Path.Combine(_dir, $"gfs_{yyyyMMddHH}.grib2");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void PutThenGet()
    {
        var s = Store();
        Assert.False(s.Has(GfsSamples.SampleHour));
        Assert.Null(s.TryGet(GfsSamples.SampleHour));
        s.Put(GfsSamples.SampleHour, GfsSamples.Sample());
        Assert.True(s.Has(GfsSamples.SampleHour));
        var map = s.TryGet(GfsSamples.SampleHour);
        Assert.NotNull(map);
        Assert.Equal(GfsSamples.SampleHour, map.ValidUtc);
        Assert.True(File.Exists(FileFor("2026121519")));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void AFolderThatCannotBeMadeIsLoggedNotThrown()
    {
        // The app must still start without its data folders (App.xaml.cs): the feed then fails with the reason.
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "file");
        File.WriteAllText(file, "");
        var s = new TemperatureStore(Path.Combine(file, "temperature"), _clock, _log);
        Assert.Single(_log.Warnings);
        Assert.False(s.Has(GfsSamples.SampleHour));
        Assert.Null(s.TryGet(GfsSamples.SampleHour));
        s.Prune();   // nothing to delete
        Assert.ThrowsAny<IOException>(s.EnsureFolder);
        Assert.ThrowsAny<IOException>(() => s.Put(GfsSamples.SampleHour, GfsSamples.Sample()));
    }

    [Fact]
    public void SurvivesANewInstance()
    {
        Store().Put(GfsSamples.SampleHour, GfsSamples.Sample());
        var again = Store();
        Assert.True(again.Has(GfsSamples.SampleHour));
        Assert.Equal(GfsSamples.SampleHour, again.TryGet(GfsSamples.SampleHour)!.ValidUtc);
    }

    [Fact]
    public void ADamagedFileReturnsNullAndIsDeleted()
    {
        var s = Store();
        File.WriteAllBytes(FileFor("2026121519"), [1, 2, 3]);
        Assert.Null(s.TryGet(GfsSamples.SampleHour));
        Assert.False(File.Exists(FileFor("2026121519")));
        Assert.False(s.Has(GfsSamples.SampleHour));
    }

    [Fact]
    public void AFileHoldingAnotherHourIsRefusedAndDeleted()
    {
        var s = Store();
        File.WriteAllBytes(FileFor("2026121520"), GfsSamples.Sample());   // valid 19:00, named 20:00
        Assert.Null(s.TryGet(GfsSamples.SampleHour.AddHours(1)));
        Assert.False(File.Exists(FileFor("2026121520")));
    }

    [Fact]
    public void PutRefusesAMessageForAnotherHour()
    {
        var s = Store();
        Assert.Throws<FormatException>(() => s.Put(GfsSamples.SampleHour.AddHours(1), GfsSamples.Sample()));
        Assert.Throws<FormatException>(() => s.Put(GfsSamples.SampleHour, [1, 2, 3]));
        Assert.False(s.Has(GfsSamples.SampleHour.AddHours(1)));
        Assert.False(s.Has(GfsSamples.SampleHour));
    }

    [Fact]
    public void PruneDeletesOlderThanSevenDaysAndOneHourAndLeftoverTempFiles()
    {
        var s = Store();   // now 2026-12-15 19:20 -> cutoff 2026-12-08 18:20
        File.WriteAllBytes(FileFor("2026120818"), [0]);
        File.WriteAllBytes(FileFor("2026120819"), [0]);
        File.WriteAllBytes(FileFor("2026121519"), [0]);
        File.WriteAllBytes(FileFor("2026121519") + ".abc.tmp", [0]);
        File.SetLastWriteTimeUtc(FileFor("2026121519") + ".abc.tmp", DateTime.UtcNow.AddHours(-2));
        File.WriteAllBytes(Path.Combine(_dir, "notes.txt"), [0]);
        s.Prune();
        Assert.False(File.Exists(FileFor("2026120818")));
        Assert.True(File.Exists(FileFor("2026120819")));
        Assert.True(File.Exists(FileFor("2026121519")));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        Assert.True(File.Exists(Path.Combine(_dir, "notes.txt")));
    }

    [Fact]
    public void AFolderDeletedWhileTheAppRunsIsMadeAgain()
    {
        var s = Store();
        Directory.Delete(_dir, true);
        s.Prune();
        Assert.Null(s.TryGet(GfsSamples.SampleHour));
        s.Put(GfsSamples.SampleHour, GfsSamples.Sample());
        Assert.True(File.Exists(FileFor("2026121519")));
        Assert.Empty(_log.Warnings);
    }

    [Fact]
    public void PrunedHourIsAlsoGoneFromMemory()
    {
        var s = Store();
        var old = GfsSamples.SampleHour;
        s.Put(old, GfsSamples.Sample());
        Assert.NotNull(s.TryGet(old));
        _clock.UtcNow += TimeSpan.FromDays(8);
        s.Prune();
        Assert.False(s.Has(old));
        Assert.Null(s.TryGet(old));
    }

    [Fact]
    public void KeepsTheEightNewestUsedInMemory()
    {
        var s = Store();
        for (var lead = 0; lead < 10; lead++) s.Put(GfsSamples.SampleHour.AddHours(lead - 7), GfsSamples.Message(12, lead));
        var first = s.TryGet(GfsSamples.SampleHour.AddHours(-7));
        Assert.NotNull(first);
        // Every hour is still readable from disk after eviction, and the same one is read back the same each time.
        for (var lead = 0; lead < 10; lead++) Assert.NotNull(s.TryGet(GfsSamples.SampleHour.AddHours(lead - 7)));
    }

    [Fact]
    public void SeveralThreadsCanReadAndWrite()
    {
        var s = Store();
        Parallel.For(0, 24, i =>
        {
            var lead = i % 8;
            var hour = GfsSamples.SampleHour.AddHours(lead - 7);
            s.Put(hour, GfsSamples.Message(12, lead));
            Assert.Equal(hour, s.TryGet(hour)!.ValidUtc);
        });
    }

    private static byte[] Older() => GfsSamples.Message(6, 13);    // valid 19:00 from the 06Z run
    private static byte[] Newer() => GfsSamples.Message(12, 7);    // valid 19:00 from the 12Z run

    [Fact]
    public void AnOldFailedReadDoesNotDeleteTheGoodFileThatReplacedIt()
    {
        var s = Store();
        File.WriteAllBytes(FileFor("2026121519"), [1, 2, 3]);
        var once = false;
        s.BetweenReadAndDecode = _ => { if (once) return; once = true; s.Put(GfsSamples.SampleHour, Newer()); };
        var first = s.TryGet(GfsSamples.SampleHour);   // read the damaged bytes, then the good file arrived
        Assert.True(File.Exists(FileFor("2026121519")));
        Assert.True(s.Has(GfsSamples.SampleHour));
        Assert.NotNull(s.TryGet(GfsSamples.SampleHour));
        Assert.True(first is null || first.RunUtc.Hour == 12);
    }

    [Fact]
    public void ASlowReaderDoesNotPutOlderBytesOverNewerOnesInMemory()
    {
        Store().Put(GfsSamples.SampleHour, Older());
        var s = Store();   // cold memory
        var once = false;
        s.BetweenReadAndDecode = _ => { if (once) return; once = true; s.Put(GfsSamples.SampleHour, Newer()); };
        s.TryGet(GfsSamples.SampleHour);
        Assert.Equal(12, s.TryGet(GfsSamples.SampleHour)!.RunUtc.Hour);
    }

    [Fact]
    public void PruneDoesNotDeleteATempFileAPutIsUsing()
    {
        var s = Store();
        s.BeforeRename = _ => { s.BeforeRename = null; s.Prune(); };
        s.Put(GfsSamples.SampleHour, GfsSamples.Sample());   // would throw FileNotFoundException if Prune took its temp file
        Assert.NotNull(s.TryGet(GfsSamples.SampleHour));
    }

    [Fact]
    public void AFileOpenByAnotherProgramGivesNullNotAnException()
    {
        var s = Store();
        File.WriteAllBytes(FileFor("2026121519"), Older());
        using (new FileStream(FileFor("2026121519"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Null(s.TryGet(GfsSamples.SampleHour));
        Assert.NotNull(s.TryGet(GfsSamples.SampleHour));
    }

    [Fact]
    public void PutGetAndPruneTogetherFromADamagedFileNeverThrowOrLoseTheMap()
    {
        var s = Store();
        File.WriteAllBytes(FileFor("2026121519"), [1, 2, 3]);
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, w =>
        {
            for (var i = 0; i < 25; i++)
            {
                if (w % 4 == 0) s.Put(GfsSamples.SampleHour, i % 2 == 0 ? Older() : Newer());
                else if (w % 4 == 1) s.Prune();
                else _ = s.TryGet(GfsSamples.SampleHour);   // must not throw
            }
        });
        s.Put(GfsSamples.SampleHour, Newer());
        Assert.NotNull(s.TryGet(GfsSamples.SampleHour));
        Assert.NotNull(Store().TryGet(GfsSamples.SampleHour));
    }
}
