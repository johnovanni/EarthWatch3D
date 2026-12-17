using System.Globalization;
using System.IO.Compression;
using System.Text;
using GlobeCore.Logging;

namespace EarthWatch3D.Core.Temperature.Climate;

/// <summary>The yearly maps and when they were made.</summary>
/// <param name="DownloadedUtc">When the maps (or, if only the global means changed, the means) were last changed.</param>
public sealed record ClimateRecord(IReadOnlyList<ClimateYear> Years, DateTime DownloadedUtc);

/// <summary>The ETags NASA sent with the map file and the table the saved record was made from; null if there is none.</summary>
public readonly record struct ClimateETags(string? Map, string? Table);

/// <summary>NASA's newest map file, when the app could not use it.</summary>
/// <param name="CheckedUtc">When NASA was last asked and still had it.</param>
/// <param name="ETag">Its ETag, or null if there is none to ask with.</param>
/// <param name="Readable">It could be read, but had less in it than the saved record.</param>
public sealed record RefusedClimateMap(DateTime CheckedUtc, string? ETag, bool Readable);

/// <summary>
/// Keeps NASA's climate record on disk as only what the app computes from it: one compact file, <c>climate.bin</c>. It starts
/// with the 8 characters EW3DCLIM and a version number (little-endian Int32, now 1); the rest is gzip of: UTC ticks (Int64),
/// the map ETag and the table ETag (each a 0xFF byte for none, otherwise a 0 byte, a UInt16 length of at most 512 and that many
/// UTF-8 bytes), the year count (Int32, 1 to 1000), then per year: year (Int32, 1000 to 9999, rising), months and last month
/// (bytes, 1 to 12), IsPartial (byte, 1 exactly when months are under 12), has-mean (byte), the mean (Double, 0 if none),
/// and the 180 x 90 float values as 4 planes of 16,200 bytes (first every value's lowest byte, then the next ... which
/// compresses far better than the floats side by side). The values are the exact floats that were computed, NaN included.
/// The file is written under a temporary name and renamed. A file with an unknown version, a damaged file, or anything out
/// of range is deleted and treated as nothing saved. The time of the last check is kept apart (<c>climate_checked.txt</c>) so a
/// check that finds nothing new does not rewrite the maps. A map file of NASA's that could not be used is noted in
/// <c>climate_refused.txt</c>, so that it is not downloaded again: four lines with this app's version (another version may be able to
/// read the file, so it ignores the note), UTC ticks, "readable" or "unreadable", and the ETag or nothing. Safe to call from any thread.
/// </summary>
public sealed class ClimateStore
{
    private const string Magic = "EW3DCLIM";
    private const int Version = 1, MaxYears = 1000, MaxETag = 512, Cells = 180 * 90, MaxFileBytes = 64 * 1000 * 1000;
    private const string FileName = "climate.bin", CheckedName = "climate_checked.txt", RefusedName = "climate_refused.txt";

    private readonly string _dir;
    private readonly IAppLog _log;
    private readonly object _gate = new();
    private long _version;   // bumped whenever the file is replaced or deleted
    private RefusedClimateMap? _refused;
    private bool _refusedRead;   // _refused is what the file says, or newer
    private bool _unreadable;   // the last read could not open the file: said once, not at every try

    public ClimateStore(string dir, IAppLog log)
    {
        _dir = dir; _log = log;
        // Without the folder the app still starts: nothing is found here, and the feed reports why it can keep nothing.
        try { EnsureFolder(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Warn($"Could not create the climate folder {dir}: {e.Message}", e);
        }
        SweepTemporaryFiles();
    }

    // Test seam: runs after the temporary file is written, before it is renamed.
    internal Action<string>? AfterTempWritten;

    /// <summary>Deletes temporary files over an hour old: only a crash or a full disk leaves one that long.</summary>
    private void SweepTemporaryFiles()
    {
        try
        {
            foreach (var path in Directory.GetFiles(_dir, "climate*.tmp"))
                if (File.GetLastWriteTimeUtc(path) < DateTime.UtcNow - TimeSpan.FromHours(1)) TryDelete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // no folder, so nothing is left in it
    }

    /// <summary>Makes the folder if it is missing (it can be deleted while the app runs). Throws if it cannot be made.</summary>
    public void EnsureFolder() => Directory.CreateDirectory(_dir);

    private string DataPath => Path.Combine(_dir, FileName);
    private string CheckedPath => Path.Combine(_dir, CheckedName);
    private string RefusedPath => Path.Combine(_dir, RefusedName);

    /// <summary>The saved record, or null if there is none or the file was not usable (then it is deleted).</summary>
    public ClimateRecord? Load() => Read(headerOnly: false).Record;

    /// <summary>
    /// The saved record with its ETags; null if nothing is saved (or the file was not usable and was deleted).
    /// Unlike <see cref="Load"/> it does not treat a file that cannot be read right now (held by another program) as nothing saved.
    /// </summary>
    /// <exception cref="IOException">The file exists but cannot be read now; try again later.</exception>
    public (ClimateRecord? Record, ClimateETags ETags) LoadWithETags()
    {
        var (record, etags, unreadable, _) = Read(headerOnly: false);
        if (unreadable) throw new IOException("The saved climate record cannot be read right now.");
        return (record, etags);
    }

    /// <summary>The ETags of the saved record; both null if there is none.</summary>
    public ClimateETags ETags => Read(headerOnly: true).ETags;

    /// <summary>
    /// When the saved maps (or, if only the global means changed, the means) were last changed: <see cref="ClimateRecord.DownloadedUtc"/>,
    /// read from the file's start without decoding the maps. Null if nothing is saved or the file cannot be used now. Reads the file:
    /// not for the UI thread.
    /// </summary>
    public DateTime? DownloadedUtc => Read(headerOnly: true).Downloaded;

    /// <summary>When NASA's files were last checked successfully; null if never, or if nothing is saved.</summary>
    public DateTime? CheckedUtc
    {
        get
        {
            lock (_gate)
            {
                try
                {
                    if (!File.Exists(DataPath)) return null;
                    var text = File.ReadAllText(CheckedPath).Trim();
                    return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                        && ticks is >= 0 and <= 3155378975999999999L
                        ? new DateTime(ticks, DateTimeKind.Utc) : null;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
            }
        }
    }

    /// <summary>Remembers the time of the last successful check. Throws if the file cannot be written.</summary>
    public void MarkChecked(DateTime utc)
    {
        WriteText(CheckedPath, utc.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
    }

    private void WriteText(string path, string text)
    {
        EnsureFolder();
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, text); }
        catch { TryDelete(temp); throw; }
        Replace(temp, path, bumpVersion: false);
    }

    /// <summary>The map file that was refused at the last check, or null if there was none. Forgotten when a record is saved.</summary>
    public RefusedClimateMap? Refused
    {
        get
        {
            lock (_gate)
            {
                if (!_refusedRead) _refused = ReadRefused();
                _refusedRead = true;
                return _refused;
            }
        }
    }

    private RefusedClimateMap? ReadRefused()
    {
        try
        {
            if (!File.Exists(RefusedPath)) return null;
            var lines = File.ReadAllLines(RefusedPath);
            if (lines.Length is < 3 or > 4 || lines[0] != AppInfo.Version || lines[2] is not ("readable" or "unreadable")
                || !long.TryParse(lines[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) || ticks > DateTime.MaxValue.Ticks) return null;
            return new RefusedClimateMap(new DateTime(ticks, DateTimeKind.Utc), lines.Length == 4 && lines[3].Length > 0 ? lines[3] : null, lines[2] == "readable");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Remembers a map file that could not be used. If it cannot be written, it is remembered until the app closes. An ETag too
    /// long to keep is kept as none.
    /// </summary>
    public void MarkRefused(RefusedClimateMap refused)
    {
        if (!FitsETag(refused.ETag)) refused = refused with { ETag = null };
        lock (_gate) (_refused, _refusedRead) = (refused, true);
        try
        {
            WriteText(RefusedPath, string.Join('\n', AppInfo.Version, refused.CheckedUtc.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture),
                refused.Readable ? "readable" : "unreadable", refused.ETag));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Could not note that NASA's climate file was refused: {e.Message}", e);
        }
    }

    /// <summary>Forgets the refused map file: NASA no longer has it.</summary>
    public void ForgetRefused()
    {
        lock (_gate)
        {
            (_refused, _refusedRead) = (null, true);
            TryDelete(RefusedPath);
        }
    }

    /// <summary>Keeps the record and the ETags (written under a temporary name, then renamed), and counts it as checked at <see cref="ClimateRecord.DownloadedUtc"/>.</summary>
    /// <exception cref="ArgumentException">The record is not something this file can hold (no years, years not rising, a map that is not 180 x 90).</exception>
    /// <remarks>An ETag too long to keep is kept as none: the next check then downloads again, but the data is not lost.</remarks>
    public void Save(ClimateRecord record, string? mapETag, string? tableETag)
    {
        if (!FitsETag(mapETag)) mapETag = null;
        if (!FitsETag(tableETag)) tableETag = null;
        ArgumentNullException.ThrowIfNull(record);
        var bytes = Encode(record, mapETag, tableETag);
        EnsureFolder();
        var temp = DataPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            AfterTempWritten?.Invoke(temp);
        }
        catch { TryDelete(temp); throw; }
        Replace(temp, DataPath, bumpVersion: true);
        ForgetRefused();
        // The record is kept by now: a failed note of the time must not make it look as if it was not.
        try { MarkChecked(record.DownloadedUtc); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"The climate record was kept, but the time of the check could not be written: {e.Message}", e);
        }
    }

    private static bool FitsETag(string? etag) => etag is null || Encoding.UTF8.GetByteCount(etag) <= MaxETag;

    private void Replace(string temp, string path, bool bumpVersion)
    {
        try
        {
            lock (_gate)
            {
                File.Move(temp, path, overwrite: true);
                if (bumpVersion) _version++;
            }
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    private (ClimateRecord? Record, ClimateETags ETags, bool Unreadable, DateTime? Downloaded) Read(bool headerOnly)
    {
        // Windows will not rename over a file that is open, so the (fast) read is under the lock with Save's rename. The decode,
        // which is slower, is outside it; the version says whether what was decoded is still what is on disk.
        for (var attempt = 0; ; attempt++)
        {
            long version;
            byte[] bytes;
            lock (_gate)
            {
                version = _version;
                try
                {
                    using var fs = new FileStream(DataPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (fs.Length > MaxFileBytes) { Discard(version, "The file is larger than any climate record can be."); return (null, default, false, null); }
                    bytes = new byte[fs.Length];
                    fs.ReadExactly(bytes);
                    _unreadable = false;
                }
                catch (FileNotFoundException) { return (null, default, false, null); }
                catch (DirectoryNotFoundException) { return (null, default, false, null); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (!_unreadable) _log.Warn($"The climate record could not be read: {e.Message}", e);
                    _unreadable = true;
                    return (null, default, true, null);
                }
            }

            ClimateRecord? record = null;
            ClimateETags etags = default;
            DateTime? downloaded = null;
            string? problem = null;
            try { (record, etags, downloaded) = Decode(bytes, headerOnly); }
            catch (Exception e) when (e is FormatException or EndOfStreamException or InvalidDataException or ArgumentException or OverflowException)
            {
                problem = e.Message;
            }

            lock (_gate)
            {
                if (_version != version)
                {
                    if (attempt < 3) continue;   // replaced while it was decoded
                    return (record, etags, false, downloaded);
                }
                if (problem is not null) { Discard(version, problem); return (null, default, false, null); }
                return (record, etags, false, downloaded);
            }
        }
    }

    private void Discard(long version, string problem)
    {
        lock (_gate)
        {
            if (_version != version) return;
            _log.Warn($"The saved climate record is not usable and was deleted: {problem}");
            TryDelete(DataPath);
            TryDelete(CheckedPath);
            _version++;
        }
    }

    private static byte[] Encode(ClimateRecord record, string? mapETag, string? tableETag)
    {
        var years = record.Years;
        if (years.Count is < 1 or > MaxYears) throw new ArgumentException("A record needs 1 to 1000 years.", nameof(record));
        using var file = new MemoryStream();
        file.Write(Encoding.ASCII.GetBytes(Magic));
        file.Write(BitConverter.GetBytes(Version).AsSpan(0, 4));   // little-endian on every platform .NET runs on here
        using (var gz = new GZipStream(file, CompressionLevel.Optimal, leaveOpen: true))
        using (var w = new BinaryWriter(gz, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(record.DownloadedUtc.ToUniversalTime().Ticks);
            WriteETag(w, mapETag);
            WriteETag(w, tableETag);
            w.Write(years.Count);
            var previous = 0;
            var plane = new byte[Cells * 4];
            foreach (var y in years)
            {
                if (y.Year <= previous || y.Year > 9999 || y.Months is < 1 or > 12 || y.LastMonth is < 1 or > 12 || y.IsPartial != y.Months < 12
                    || y.Map.Width != 180 || y.Map.Height != 90)
                    throw new ArgumentException($"Year {y.Year} cannot be kept.", nameof(record));
                previous = y.Year;
                w.Write(y.Year);
                w.Write((byte)y.Months);
                w.Write((byte)y.LastMonth);
                w.Write(y.IsPartial ? (byte)1 : (byte)0);
                w.Write(y.GlobalMeanC is null ? (byte)0 : (byte)1);
                w.Write(y.GlobalMeanC ?? 0.0);
                for (var r = 0; r < 90; r++)
                    for (var c = 0; c < 180; c++)
                    {
                        var bits = BitConverter.SingleToUInt32Bits((float)y.Map.Nearest(-89 + 2.0 * r, -179 + 2.0 * c));
                        var i = r * 180 + c;
                        for (var b = 0; b < 4; b++) plane[b * Cells + i] = (byte)(bits >> (8 * b));
                    }
                w.Write(plane);
            }
        }
        return file.ToArray();
    }

    private static void WriteETag(BinaryWriter w, string? etag)
    {
        if (etag is null) { w.Write((byte)0xFF); return; }
        var bytes = Encoding.UTF8.GetBytes(etag);
        if (bytes.Length > MaxETag) throw new ArgumentException("An ETag is too long.");
        w.Write((byte)0);   // so the length below is never read as the 0xFF that means none
        w.Write((ushort)bytes.Length);
        w.Write(bytes);
    }

    private static string? ReadETag(BinaryReader r)
    {
        var flag = r.ReadByte();
        if (flag == 0xFF) return null;
        if (flag != 0) throw new FormatException("An ETag is not written as expected.");
        var length = r.ReadUInt16();
        if (length > MaxETag) throw new FormatException("An ETag is too long.");
        var bytes = r.ReadBytes(length);   // BinaryReader loops until it has them or the data ends
        if (bytes.Length != length) throw new EndOfStreamException();
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    private static (ClimateRecord? Record, ClimateETags ETags, DateTime Downloaded) Decode(byte[] bytes, bool headerOnly)
    {
        if (bytes.Length < 12 || Encoding.ASCII.GetString(bytes, 0, 8) != Magic) throw new FormatException("It is not a climate record.");
        var version = BitConverter.ToInt32(bytes, 8);
        if (version != Version) throw new FormatException($"It is version {version}; this app reads version {Version}.");
        using var gz = new GZipStream(new MemoryStream(bytes, 12, bytes.Length - 12, writable: false), CompressionMode.Decompress);
        using var r = new BinaryReader(gz, Encoding.UTF8);
        var ticks = r.ReadInt64();
        if (ticks is < 0 or > 3155378975999999999L) throw new FormatException("The time is out of range.");
        var etags = new ClimateETags(ReadETag(r), ReadETag(r));
        var downloaded = new DateTime(ticks, DateTimeKind.Utc);
        if (headerOnly) return (null, etags, downloaded);

        var count = r.ReadInt32();
        if (count is < 1 or > MaxYears) throw new FormatException($"The year count {count} is out of range.");
        var years = new List<ClimateYear>(count);
        var previous = 0;
        var plane = new byte[Cells * 4];
        for (var n = 0; n < count; n++)
        {
            var year = r.ReadInt32();
            int months = r.ReadByte(), last = r.ReadByte(), partial = r.ReadByte(), hasMean = r.ReadByte();
            var mean = r.ReadDouble();
            if (year <= previous || year > 9999 || months is < 1 or > 12 || last is < 1 or > 12 || partial > 1 || (partial == 1) != months < 12
                || hasMean > 1 || !double.IsFinite(mean) || Math.Abs(mean) > 50)
                throw new FormatException($"The entry {n + 1} is out of range.");
            previous = year;
            gz.ReadExactly(plane);   // a decompressing stream may return less than asked for
            var values = new float[Cells];
            for (var i = 0; i < Cells; i++)
            {
                var bits = (uint)plane[i] | (uint)plane[Cells + i] << 8 | (uint)plane[2 * Cells + i] << 16 | (uint)plane[3 * Cells + i] << 24;
                var v = BitConverter.UInt32BitsToSingle(bits);
                if (!float.IsNaN(v) && Math.Abs(v) > 50) throw new FormatException($"A value of {year} is out of range.");
                values[i] = v;
            }
            years.Add(new ClimateYear(year, months, last, partial == 1, new ScalarGrid(180, 90, -89, 2, -179, 2, values),
                hasMean == 1 ? mean : null));
        }
        if (r.Read(plane, 0, 1) != 0) throw new FormatException("There is more in the file than it says.");
        return (new ClimateRecord(years, downloaded), etags, downloaded);
    }

    private void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Could not delete {Path.GetFileName(path)}: {e.Message}", e);
        }
    }
}
