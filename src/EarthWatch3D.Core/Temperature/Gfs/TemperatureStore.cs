using System.Globalization;
using GlobeCore.Logging;
using GlobeCore.Time;

namespace EarthWatch3D.Core.Temperature.Gfs;

/// <summary>
/// The hourly temperature maps kept on disk for the 7-day replay, one <c>gfs_yyyyMMddHH.grib2</c> file (the one
/// GRIB2 record) per valid hour, with the 8 most recently used decoded in memory. Safe to call from any thread:
/// decoding happens outside the lock, so a slow read never blocks another hour.
/// </summary>
public sealed class TemperatureStore
{
    private const int MemoryCount = 8;
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(7) + TimeSpan.FromHours(1);

    private readonly string _dir;
    private readonly IClock _clock;
    private readonly IAppLog _log;
    private readonly object _gate = new();
    private readonly Dictionary<DateTime, (TemperatureMap Map, long Used)> _memory = [];
    private readonly Dictionary<DateTime, long> _versions = [];   // bumped whenever a hour's file is replaced or pruned
    private long _tick;

    public TemperatureStore(string dir, IClock clock, IAppLog log)
    {
        _dir = dir; _clock = clock; _log = log;
        // Without the folder the app still starts: nothing is found here, and the feed reports why it can keep nothing.
        try { EnsureFolder(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Warn($"Could not create the temperature folder {dir}: {e.Message}", e);
        }
    }

    /// <summary>Makes the folder if it is missing (it can be deleted while the app runs). Throws if it cannot be made.</summary>
    public void EnsureFolder() => Directory.CreateDirectory(_dir);

    // Test seams: run at exactly the points where another thread can interleave.
    internal Action<DateTime>? BetweenReadAndDecode, BeforeRename;

    private string PathFor(DateTime hourUtc) => Path.Combine(_dir, "gfs_" + hourUtc.ToString("yyyyMMddHH", CultureInfo.InvariantCulture) + ".grib2");

    public bool Has(DateTime hourUtc)
    {
        lock (_gate) if (_memory.ContainsKey(hourUtc)) return true;
        return File.Exists(PathFor(hourUtc));
    }

    /// <summary>The map for the hour, or null if there is none. A file that is damaged or holds another hour is deleted.</summary>
    public TemperatureMap? TryGet(DateTime hourUtc)
    {
        var path = PathFor(hourUtc);
        // A Put or Prune can replace the file while it is being read; the version says whether what was read is still current.
        for (var attempt = 0; ; attempt++)
        {
            long version;
            byte[] bytes;
            // Windows will not rename over a file that is open, even with sharing flags, so the (fast) read of the 0.9 MB
            // file is under the lock with Put's rename and Prune's delete. Only the decode, which is slow, is outside it.
            lock (_gate)
            {
                if (_memory.TryGetValue(hourUtc, out var m)) { _memory[hourUtc] = (m.Map, ++_tick); return m.Map; }
                version = _versions.GetValueOrDefault(hourUtc);
                try
                {
                    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    bytes = new byte[fs.Length];
                    fs.ReadExactly(bytes);
                }
                catch (FileNotFoundException) { return null; }
                catch (DirectoryNotFoundException) { return null; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _log.Warn($"Temperature map for {hourUtc:yyyy-MM-dd HH}:00 UTC could not be read: {e.Message}", e);
                    return null;
                }
            }

            BetweenReadAndDecode?.Invoke(hourUtc);
            TemperatureMap? map = null;
            string? problem = null;
            try
            {
                map = Gfs.Grib2Temperature.Read(bytes);
                if (map.ValidUtc != hourUtc) { problem = $"The file is for {map.ValidUtc:yyyy-MM-dd HH}:00 UTC, not {hourUtc:yyyy-MM-dd HH}:00 UTC."; map = null; }
            }
            catch (FormatException e) { problem = e.Message; }

            lock (_gate)
            {
                if (_versions.GetValueOrDefault(hourUtc) != version)
                {
                    // The file changed after it was read: what was read says nothing about the file there now.
                    if (attempt < 3) continue;
                    return map;
                }
                if (map is null)
                {
                    _log.Warn($"Temperature map file {Path.GetFileName(path)} is not usable and was deleted: {problem}");
                    TryDelete(path);
                    return null;
                }
                Remember(map);
                return map;
            }
        }
    }

    /// <summary>Checks the GRIB2 message is the 2 m temperature for exactly this hour, then keeps it (written under a temporary name, then renamed).</summary>
    /// <exception cref="FormatException">The message is damaged or is for another hour; nothing is kept.</exception>
    public void Put(DateTime hourUtc, byte[] message)
    {
        var map = Gfs.Grib2Temperature.Read(message);
        if (map.ValidUtc != hourUtc)
            throw new FormatException($"The record is valid for {map.ValidUtc:yyyy-MM-dd HH}:00 UTC, not {hourUtc:yyyy-MM-dd HH}:00 UTC.");
        var path = PathFor(hourUtc);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        EnsureFolder();
        File.WriteAllBytes(temp, message);
        BeforeRename?.Invoke(hourUtc);
        try
        {
            lock (_gate)
            {
                File.Move(temp, path, overwrite: true);
                _versions[hourUtc] = _versions.GetValueOrDefault(hourUtc) + 1;
                Remember(map);
            }
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>Deletes maps for hours more than 7 days and 1 hour old, and temporary files over an hour old (a crash left them). A folder that cannot be read is logged, not thrown.</summary>
    public void Prune()
    {
        var cutoff = _clock.UtcNow - KeepFor;
        lock (_gate)
        {
            string[] files = [];
            try { files = Directory.GetFiles(_dir, "gfs_*"); }
            catch (DirectoryNotFoundException) { }   // nothing is kept
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Could not look for old temperature maps: {e.Message}", e);
            }
            foreach (var path in files)
            {
                var name = Path.GetFileName(path);
                // A temporary file is a Put's work in progress unless it is old: only a crash leaves one that long.
                if (name.EndsWith(".tmp", StringComparison.Ordinal))
                {
                    if (File.GetLastWriteTimeUtc(path) < DateTime.UtcNow - TimeSpan.FromHours(1)) TryDelete(path);
                    continue;
                }
                if (name.Length == "gfs_yyyyMMddHH.grib2".Length && name.EndsWith(".grib2", StringComparison.Ordinal)
                    && DateTime.TryParseExact(name.AsSpan(4, 10), "yyyyMMddHH", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var hour)
                    && hour < cutoff)
                {
                    TryDelete(path);
                    _versions[hour] = _versions.GetValueOrDefault(hour) + 1;
                    _memory.Remove(hour);
                }
            }
            foreach (var h in _memory.Keys.Where(h => h < cutoff).ToList()) _memory.Remove(h);
        }
    }

    private void Remember(TemperatureMap map)
    {
        lock (_gate)
        {
            _memory[map.ValidUtc] = (map, ++_tick);
            while (_memory.Count > MemoryCount)
                _memory.Remove(_memory.MinBy(kv => kv.Value.Used).Key);
        }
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
