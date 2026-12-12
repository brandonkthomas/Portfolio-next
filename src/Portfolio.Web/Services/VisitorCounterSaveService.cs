using Microsoft.Extensions.Options;
using Portfolio.Web.Configuration;

namespace Portfolio.Web.Services;

/// <summary>
/// Saves the visitor count on an interval and once more at shutdown, so a crash loses at most one interval of counts
/// </summary>
public sealed class VisitorCounterSaveService(
    VisitorCounter counter,
    IOptions<VisitorOptions> options,
    TimeProvider time,
    ILogger<VisitorCounterSaveService> logger) : BackgroundService
{
    /// <summary>Saves a changed count every interval and prunes expired addresses.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.FlushInterval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                counter.PruneExpired();
                await SaveAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>Saves the final count during graceful shutdown.</summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await SaveAsync(cancellationToken);
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await counter.SaveAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception, "Saving the visitor count failed; retrying next interval.");
        }
    }
}
