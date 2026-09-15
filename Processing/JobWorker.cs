using BulkDataProcessingPlatform.Api.Options;
using Microsoft.Extensions.Options;
using Npgsql;

namespace BulkDataProcessingPlatform.Api.Processing;

// Runs N independent claim loops per instance. Every instance runs this; the DB decides who gets which job.
public sealed class JobWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<ProcessingOptions> options,
    IConfiguration configuration,
    ILogger<JobWorker> logger) : BackgroundService
{
    private readonly ProcessingOptions _opt = options.Value;
    private readonly string _connectionString = configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("DefaultConnection is not configured.");

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var loops = Enumerable.Range(0, Math.Max(1, _opt.Workers))
            .Select(i => LoopAsync($"{Environment.MachineName}-{i}-{Guid.NewGuid():N}"[..Math.Min(40, Environment.MachineName.Length + 36)], stoppingToken))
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
                jobId = await ClaimAsync(workerId, ct);
                if (jobId is null)
                {
                    await Task.Delay(TimeSpan.FromSeconds(_opt.PollSeconds), ct);
                    continue;
                }

                using var scope = scopeFactory.CreateScope();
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

    private async Task<Guid?> ClaimAsync(string workerId, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(ct);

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
}
