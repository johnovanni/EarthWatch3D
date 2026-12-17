using System.Globalization;

namespace EarthWatch3D.Core.Temperature.Gfs;

/// <summary>
/// One hour's file of a NOAA GFS run in the public S3 archive: the run's start and how many hours into it the file is.
/// Also chooses which runs may hold a wanted hour, and finds the temperature record in a file's text index.
/// </summary>
/// <param name="RunUtc">When the run started (00, 06, 12 or 18 UTC).</param>
/// <param name="LeadHours">Hours after the run's start that this file is valid for.</param>
public sealed record GfsFile(DateTime RunUtc, int LeadHours)
{
    /// <summary>The oldest run that may serve an hour: leads over this are not used.</summary>
    public const int MaxLeadHours = 12;
    /// <summary>A run counts as posted only this long after it started (the hour-6 file has taken 3 h 33 min to 3 h 50 min).</summary>
    public static readonly TimeSpan PostingDelay = TimeSpan.FromHours(3);

    private const string Bucket = "https://noaa-gfs-bdp-pds.s3.amazonaws.com/";

    public Uri Data => new(string.Create(CultureInfo.InvariantCulture,
        $"{Bucket}gfs.{RunUtc:yyyyMMdd}/{RunUtc:HH}/atmos/gfs.t{RunUtc:HH}z.pgrb2.0p25.f{LeadHours:000}"));

    public Uri Index => new(Data + ".idx");

    /// <summary>
    /// The files that can serve <paramref name="hourUtc"/>, newest run first: runs that started at or before the hour, at most
    /// <see cref="MaxLeadHours"/> hours before it, and started at least <see cref="PostingDelay"/> before <paramref name="nowUtc"/>.
    /// </summary>
    public static IReadOnlyList<GfsFile> Candidates(DateTime hourUtc, DateTime nowUtc)
    {
        var list = new List<GfsFile>();
        var run = new DateTime(hourUtc.Year, hourUtc.Month, hourUtc.Day, hourUtc.Hour / 6 * 6, 0, 0, DateTimeKind.Utc);
        for (; (hourUtc - run).TotalHours <= MaxLeadHours; run = run.AddHours(-6))
            if (nowUtc - run >= PostingDelay)
                list.Add(new GfsFile(run, (int)(hourUtc - run).TotalHours));
        return list;
    }

    /// <summary>
    /// The first and last byte of the "TMP:2 m above ground" record in a run file's text index (lines of
    /// <c>number:offset:d=run:variable:level:forecast:</c>): its offset, and the next line's offset minus one.
    /// </summary>
    /// <exception cref="FormatException">There is no such record, it is the last line, or the offsets do not make sense.</exception>
    public static (long From, long To) FindTemperature(string index)
    {
        ArgumentNullException.ThrowIfNull(index);
        var lines = index.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < lines.Length; i++)
        {
            var f = lines[i].Split(':');
            if (f.Length < 6 || f[3] != "TMP" || f[4] != "2 m above ground") continue;
            if (i + 1 >= lines.Length) throw new FormatException("The GFS index has the temperature record last, so its length is unknown.");
            var from = Offset(lines[i]);
            var next = Offset(lines[i + 1]);
            if (next <= from) throw new FormatException("The GFS index offsets are not increasing.");
            return (from, next - 1);
        }
        throw new FormatException("The GFS index has no TMP:2 m above ground record.");
    }

    private static long Offset(string line)
    {
        var f = line.Split(':');
        if (f.Length < 2 || !long.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out var v))
            throw new FormatException("A line of the GFS index has no byte offset.");
        return v;
    }

    /// <summary>The whole hour nearest <paramref name="utc"/>; exactly half past rounds up.</summary>
    public static DateTime NearestHour(DateTime utc)
    {
        var h = new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, DateTimeKind.Utc);
        return utc - h >= TimeSpan.FromMinutes(30) ? h.AddHours(1) : h;
    }
}
