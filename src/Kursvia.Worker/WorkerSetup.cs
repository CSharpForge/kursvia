using Kursvia.Core.Processing;
using Kursvia.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Kursvia.Worker;

/// <summary>Everything the worker host needs; shared by Program and the end-to-end tests.</summary>
public static class WorkerSetup
{
    public static HostApplicationBuilder Configure(HostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddKursviaCore(builder.Configuration);
        builder.Services.AddHostedService<PipelineWorker>();
        builder.Services.AddHostedService<MaintenanceWorker>();
        return builder;
    }
}

/// <summary>
/// Recovers interrupted runs once, then keeps <c>Pipeline:Concurrency</c> slots taking queued versions (PIP-018).
/// Run exactly one worker process: recovery assumes no other worker is mid-run.
/// </summary>
public sealed partial class PipelineWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<PipelineWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using (var scope = scopes.CreateScope())
        {
            var recovered = await scope.ServiceProvider.GetRequiredService<PackageProcessor>().RecoverInterruptedAsync(stoppingToken).ConfigureAwait(false);
            if (recovered > 0)
            {
                LogRecovered(logger, recovered);
            }
        }

        var slots = Math.Max(1, configuration.GetValue("Pipeline:Concurrency", 2));
        var idle = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("Pipeline:IdleSeconds", 5)));
        await Task.WhenAll(Enumerable.Range(0, slots).Select(_ => SlotAsync(idle, stoppingToken))).ConfigureAwait(false);
    }

    private async Task SlotAsync(TimeSpan idle, CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var report = await scope.ServiceProvider.GetRequiredService<PackageProcessor>().ProcessNextAsync(stoppingToken).ConfigureAwait(false);
                if (report is null)
                {
                    await Task.Delay(idle, stoppingToken).ConfigureAwait(false);
                    continue;
                }

                LogProcessed(logger, report.VersionId, report.Result.GetType().Name);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // One failed version must not stop the worker; the processor has already requeued it.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogFailed(logger, ex);
                await Task.Delay(idle, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Put {Count} interrupted versions back in the queue")]
    private static partial void LogRecovered(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Checked version {VersionId}: {Result}")]
    private static partial void LogProcessed(ILogger logger, Guid versionId, string result);

    [LoggerMessage(Level = LogLevel.Error, Message = "Checking a version failed unexpectedly; it was put back in the queue")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

/// <summary>Removes abandoned uploads (UPL-007) and rescans published content (PIP-015) every <c>Maintenance:IntervalMinutes</c>.</summary>
public sealed partial class MaintenanceWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<MaintenanceWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(1, configuration.GetValue("Maintenance:IntervalMinutes", 60)));
        var batch = Math.Max(1, configuration.GetValue("Maintenance:RescanBatch", 50));
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var removed = await scope.ServiceProvider.GetRequiredService<UploadJanitor>().RemoveAbandonedAsync(stoppingToken).ConfigureAwait(false);
                var rescan = await scope.ServiceProvider.GetRequiredService<Rescanner>().RescanDueAsync(batch, stoppingToken).ConfigureAwait(false);
                LogDone(logger, removed, rescan.Scanned, rescan.Disabled, rescan.Deferred);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Maintenance retries on the next tick.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Maintenance: removed {Removed} abandoned uploads; rescanned {Scanned}, disabled {Disabled}, deferred {Deferred}")]
    private static partial void LogDone(ILogger logger, int removed, int scanned, int disabled, bool deferred);

    [LoggerMessage(Level = LogLevel.Error, Message = "Maintenance failed; it will run again at the next interval")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
