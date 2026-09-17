using BulkDataProcessingPlatform.Api.Data;
using BulkDataProcessingPlatform.Api.Entities;
using BulkDataProcessingPlatform.Api.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BulkDataProcessingPlatform.Api.Processing;

public sealed class JobWorker(IServiceScopeFactory scopes, IOptions<ProcessingOptions> options, ILogger<JobWorker> logger) : BackgroundService
{
    private readonly ProcessingOptions _opt = options.Value;

    protected override Task ExecuteAsync(CancellationToken ct) =>
        Task.WhenAll(Enumerable.Range(0, Math.Max(1, _opt.Workers))
            .Select(i => LoopAsync($"worker-{i}-{Environment.ProcessId}", ct)));

    private async Task LoopAsync(string workerId, CancellationToken ct)
    {
        logger.LogInformation("Worker {Worker} started", workerId);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var job = await ClaimAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), workerId, ct);
                if (job is null)
                    await Task.Delay(TimeSpan.FromSeconds(_opt.PollSeconds), ct);
                else
                    await scope.ServiceProvider.GetRequiredService<JobImporter>().RunAsync(job, workerId, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Worker {Worker} loop error", workerId);
                await Task.Delay(TimeSpan.FromSeconds(_opt.PollSeconds), CancellationToken.None);
            }
        }

        logger.LogInformation("Worker {Worker} stopped", workerId);
    }

    private async Task<Job?> ClaimAsync(AppDbContext db, string workerId, CancellationToken ct)
    {
        await db.Jobs
            .Where(j => j.Status == JobStatus.Running && j.LockedUntil < DateTime.UtcNow && j.Attempt >= _opt.MaxAttempts)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, JobStatus.Failed)
                .SetProperty(j => j.FailureReason, "Exceeded max attempts")
                .SetProperty(j => j.CompletedAt, DateTime.UtcNow)
                .SetProperty(j => j.LockedBy, (string?)null)
                .SetProperty(j => j.LockedUntil, (DateTime?)null)
                .SetProperty(j => j.UpdatedAt, DateTime.UtcNow), ct);

        var claimed = await db.Database.ExecuteSqlAsync($"""
            UPDATE "Jobs" SET
                "Status" = {(int)JobStatus.Running},
                "LockedBy" = {workerId},
                "LockedUntil" = now() + make_interval(secs => {(double)_opt.LeaseSeconds}),
                "Attempt" = "Attempt" + 1,
                "StartedAt" = COALESCE("StartedAt", now()),
                "UpdatedAt" = now()
            WHERE "Id" = (
                SELECT "Id" FROM "Jobs"
                WHERE "Status" = {(int)JobStatus.Queued}
                   OR ("Status" = {(int)JobStatus.Running} AND "LockedUntil" < now() AND "Attempt" < {_opt.MaxAttempts})
                ORDER BY "CreatedAt"
                FOR UPDATE SKIP LOCKED
                LIMIT 1)
            """, ct);

        return claimed == 0
            ? null
            : await db.Jobs.AsNoTracking().FirstAsync(j => j.LockedBy == workerId && j.LockedUntil > DateTime.UtcNow, ct);
    }
}
