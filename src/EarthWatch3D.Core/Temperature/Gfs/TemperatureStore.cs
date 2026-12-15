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
    private long _tick;

    public TemperatureStore(string dir, IClock clock, IAppLog log)
    {
        _dir = dir; _clock = clock; _log = log;
        Directory.CreateDirectory(dir);
    }

    private string PathFor(DateTime hourUtc) => Path.Combine(_dir, "gfs_" + hourUtc.ToString("yyyyMMddHH", CultureInfo.InvariantCulture) + ".grib2");

    public bool Has(DateTime hourUtc)
    {
        lock (_gate) if (_memory.ContainsKey(hourUtc)) return true;
        return File.Exists(PathFor(hourUtc));
    }

    /// <summary>The map for the hour, or null if there is none. A file that is damaged or holds another hour is deleted.</summary>
    public TemperatureMap? TryGet(DateTime hourUtc)
    {
        lock (_gate)
            if (_memory.TryGetValue(hourUtc, out var m)) { _memory[hourUtc] = (m.Map, ++_tick); return m.Map; }

        var path = PathFor(hourUtc);
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (IOException e) { _log.Warn($"Temperature map for {hourUtc:yyyy-MM-dd HH}:00 UTC could not be read: {e.Message}", e); return null; }

        TemperatureMap map;
        try
        {
            map = Gfs.Grib2Temperature.Read(bytes);
            if (map.ValidUtc != hourUtc) throw new FormatException($"The file is for {map.ValidUtc:yyyy-MM-dd HH}:00 UTC, not {hourUtc:yyyy-MM-dd HH}:00 UTC.");
        }
        catch (FormatException e)
        {
            _log.Warn($"Temperature map file {Path.GetFileName(path)} is not usable and was deleted: {e.Message}", e);
            lock (_gate) TryDelete(path);
            return null;
        }
        Remember(map);
        return map;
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
        File.WriteAllBytes(temp, message);
        try
        {
            lock (_gate) File.Move(temp, path, overwrite: true);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
        Remember(map);
    }

    /// <summary>Deletes maps for hours more than 7 days and 1 hour old, and temporary files a crash left behind.</summary>
    public void Prune()
    {
        var cutoff = _clock.UtcNow - KeepFor;
        lock (_gate)
        {
            foreach (var path in Directory.EnumerateFiles(_dir, "gfs_*"))
            {
                var name = Path.GetFileName(path);
                if (name.EndsWith(".tmp", StringComparison.Ordinal)) { TryDelete(path); continue; }
                if (name.Length == "gfs_yyyyMMddHH.grib2".Length && name.EndsWith(".grib2", StringComparison.Ordinal)
                    && DateTime.TryParseExact(name.AsSpan(4, 10), "yyyyMMddHH", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var hour)
                    && hour < cutoff)
                {
                    TryDelete(path);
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
