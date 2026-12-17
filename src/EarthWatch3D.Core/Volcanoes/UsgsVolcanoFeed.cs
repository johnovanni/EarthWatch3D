using GlobeCore.Feeds;
using GlobeCore.Logging;

namespace EarthWatch3D.Core.Volcanoes;

/// <summary>Polls the USGS list of US volcanoes above normal alert every 30 min.</summary>
public sealed class UsgsVolcanoFeed(FeedHttp http, VolcanoStore store, IAppLog log) : IFeed
{
    private static readonly Uri Url = new("https://volcanoes.usgs.gov/hans-public/api/volcano/getElevatedVolcanoes");

    public string Name => "USGS volcanoes";
    public TimeSpan Interval => TimeSpan.FromMinutes(30);

    public async Task<FeedRunResult> RunOnceAsync(CancellationToken ct)
    {
        try
        {
            var bytes = await http.GetBytesAsync(Url, ct).ConfigureAwait(false);
            store.AddAlerts(UsgsVolcanoReader.Read(new MemoryStream(bytes), log));
            return FeedRunResult.Ok;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;   // shutdown, not a failed check
        }
        catch (Exception)
        {
            store.AlertsCheckFailed();
            throw;
        }
    }
}
