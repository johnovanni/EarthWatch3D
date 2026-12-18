using GlobeCore.Feeds;
using GlobeCore.Logging;

namespace EarthWatch3D.Core.Volcanoes;

/// <summary>Polls the Smithsonian/USGS Weekly Volcanic Activity Report every 3 h (it changes once a week).</summary>
public sealed class WeeklyReportFeed(FeedHttp http, VolcanoStore store, IAppLog log) : IFeed
{
    private static readonly Uri Url = new("https://volcano.si.edu/news/WeeklyVolcanoRSS.xml");

    public string Name => "Volcano reports";
    public TimeSpan Interval => TimeSpan.FromHours(3);

    public async Task<FeedRunResult> RunOnceAsync(CancellationToken ct)
    {
        try
        {
            var bytes = await http.GetBytesAsync(Url, ct).ConfigureAwait(false);
            var report = WeeklyReportReader.Read(new MemoryStream(bytes), log)
                ?? throw new FormatException("The weekly volcano report has no readable items");
            store.AddReport(report);
            return FeedRunResult.Ok;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;   // shutdown, not a failed check
        }
        catch (Exception)
        {
            store.ReportCheckFailed();
            throw;
        }
    }
}
