using BulkDataProcessingPlatform.Api.Data;
using BulkDataProcessingPlatform.Api.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace BulkDataProcessingPlatform.Api.Processing;

public sealed class JobWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<ProcessingOptions> options,
    ILogger<JobWorker> logger) : BackgroundService
{
    private readonly ProcessingOptions _opt = options.Value;

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var loops = Enumerable.Range(0, Math.Max(1, _opt.Workers))
            .Select(i => LoopAsync($"worker-{i}-{Guid.NewGuid():N}", stoppingToken))
            .ToList();
        return Task.WhenAll(loops);
    }

    private async Task LoopAsync(string workerId, CancellationToken ct)
    {
        logger.LogInformation("Worker {Worker} started", workerId);

        while (!ct.IsCancellationRequested)
        {
            Guid? jobId = null;
            try
            {
                using var scope = scopeFactory.CreateScope();
                jobId = await ClaimAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), workerId, ct);
                if (jobId is null)
                {
                    await Task.Delay(TimeSpan.FromSeconds(_opt.PollSeconds), ct);
                    continue;
                }

                await scope.ServiceProvider.GetRequiredService<IJobRunner>().RunAsync(jobId.Value, workerId, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Worker {Worker} loop error (job {JobId})", workerId, jobId);
                try { await Task.Delay(TimeSpan.FromSeconds(_opt.PollSeconds), ct); }
                catch (OperationCanceledException) { break; }
            }
        }

        logger.LogInformation("Worker {Worker} stopped", workerId);
    }

    private async Task<Guid?> ClaimAsync(AppDbContext db, string workerId, CancellationToken ct)
    {
        var conn = (NpgsqlConnection)db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(ct);

        try
        {
            await using (var sweep = new NpgsqlCommand(JobSql.SweepExhausted, conn))
            {
                sweep.Parameters.AddWithValue("max", _opt.MaxAttempts);
                await sweep.ExecuteNonQueryAsync(ct);
            }

            await using var claim = new NpgsqlCommand(JobSql.Claim, conn);
            claim.Parameters.AddWithValue("worker", workerId);
            claim.Parameters.AddWithValue("lease", (double)_opt.LeaseSeconds);
            claim.Parameters.AddWithValue("max", _opt.MaxAttempts);

            var result = await claim.ExecuteScalarAsync(ct);
            return result is Guid id ? id : null;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
