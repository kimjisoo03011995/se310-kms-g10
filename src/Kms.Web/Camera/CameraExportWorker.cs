using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Camera;

public sealed class CameraExportWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    TimeProvider clock,
    ILogger<CameraExportWorker> logger) : BackgroundService
{
    private static readonly TimeSpan[] RetryBackoffs =
    [
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5)
    ];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Camera:EnableBackgroundWorker", true))
            return;

        var pollSeconds = Math.Clamp(configuration.GetValue("Camera:WorkerPollSeconds", 5), 1, 60);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(pollSeconds));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunIterationAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Camera export worker iteration skipped (database may not be initialized yet).");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                    break;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    internal async Task RunIterationAsync(CancellationToken ct)
    {
        using var serviceScope = scopeFactory.CreateScope();
        var db = serviceScope.ServiceProvider.GetRequiredService<KmsDbContext>();
        var camera = serviceScope.ServiceProvider.GetRequiredService<CameraService>();
        var now = clock.GetUtcNow().UtcDateTime;

        var staleMinutes = Math.Clamp(configuration.GetValue("Camera:StaleJobMinutes", 15), 1, 120);
        var staleThreshold = now.AddMinutes(-staleMinutes);
        await db.CameraExportJobs
            .Where(x => x.Status == CameraExportStatus.Running && x.LastAttemptAtUtc != null && x.LastAttemptAtUtc < staleThreshold)
            .ExecuteUpdateAsync(set => set
                .SetProperty(x => x.Status, CameraExportStatus.Failed)
                .SetProperty(x => x.FailureMessage, "Tác vụ trích xuất quá thời gian chờ và đã được đánh dấu lỗi để thử lại."), ct);

        var maxAutoRetries = Math.Clamp(configuration.GetValue("Camera:MaxAutoRetries", 3), 0, 10);
        if (maxAutoRetries > 0)
        {
            var retryCandidates = await db.CameraExportJobs
                .Where(x => x.Status == CameraExportStatus.Failed
                            && x.AttemptCount > 0
                            && x.AttemptCount < maxAutoRetries
                            && x.LastAttemptAtUtc != null)
                .ToListAsync(ct);

            foreach (var candidate in retryCandidates)
            {
                var requestCode = await db.CameraRequests.AsNoTracking()
                    .Where(x => x.Id == candidate.CameraRequestId)
                    .Select(x => x.Code)
                    .SingleOrDefaultAsync(ct);
                if (requestCode is null)
                    continue;
                var latestOutcome = await db.AuditEvents.AsNoTracking()
                    .Where(x => x.Action == "camera.export.attempt" && x.ResourceKey == requestCode)
                    .OrderByDescending(x => x.OccurredAtUtc)
                    .Select(x => x.Outcome)
                    .FirstOrDefaultAsync(ct);
                if (!string.Equals(latestOutcome, "FailedTransient", StringComparison.Ordinal))
                    continue;

                var backoff = RetryBackoffs[Math.Min(candidate.AttemptCount - 1, RetryBackoffs.Length - 1)];
                if (candidate.LastAttemptAtUtc!.Value.Add(backoff) <= now)
                {
                    candidate.Status = CameraExportStatus.Queued;
                    await db.SaveChangesAsync(ct);
                }
            }
        }

        var nextJobIds = await db.CameraExportJobs.AsNoTracking()
            .Where(x => x.Status == CameraExportStatus.Queued)
            .OrderBy(x => x.EnqueuedAtUtc)
            .Select(x => x.Id)
            .Take(3)
            .ToListAsync(ct);

        foreach (var jobId in nextJobIds)
            await camera.ProcessExportJob(jobId, ct);
    }
}
