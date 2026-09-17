using BulkDataProcessingPlatform.Api.Data;
using BulkDataProcessingPlatform.Api.Entities;
using BulkDataProcessingPlatform.Api.Enums;
using BulkDataProcessingPlatform.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace BulkDataProcessingPlatform.Api.Processing;

public sealed class JobImporter(AppDbContext db, FileStorage storage, IOptions<ProcessingOptions> options, ILogger<JobImporter> logger)
{
    private readonly ProcessingOptions _opt = options.Value;

    public async Task RunAsync(Job job, string workerId, CancellationToken ct)
    {
        await AuditAsync(job.Attempt > 1 ? AuditAction.JobReclaimed : AuditAction.JobClaimed, job.Id,
            $"{workerId} attempt {job.Attempt} from row {job.CheckpointRow}");

        try
        {
            var status = await ImportAsync(job, workerId, ct);
            if (status is null)
                logger.LogWarning("Job {JobId}: lease lost, another worker took over", job.Id);
            else
                await SetStatusAsync(job.Id, workerId, status.Value, null);
        }
        catch (Exception ex) when (ex is InvalidFileException or FileNotFoundException)
        {
            await SetStatusAsync(job.Id, workerId, JobStatus.Failed, ex.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await SetStatusAsync(job.Id, workerId, JobStatus.Queued, null);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Job {JobId} attempt {Attempt} crashed", job.Id, job.Attempt);
            var status = job.Attempt >= _opt.MaxAttempts ? JobStatus.Failed : JobStatus.Queued;
            await SetStatusAsync(job.Id, workerId, status, $"Attempt {job.Attempt}: {ex.Message}");
        }
    }

    private async Task<JobStatus?> ImportAsync(Job job, string workerId, CancellationToken ct)
    {
        await using var file = storage.OpenRead(job.BlobKey);

        ColumnMap? map = null;
        var customers = new List<Customer>(_opt.BatchSize);
        var errors = new List<JobError>();
        var rowNumber = 0;
        var success = job.SuccessCount;
        var failure = job.FailureCount;

        await foreach (var cells in FileReader.Rows(file, job.BlobKey, ct))
        {
            if (map is null)
            {
                map = RowValidator.ParseHeader(cells);
                continue;
            }

            rowNumber++;
            if (rowNumber <= job.CheckpointRow || cells.All(string.IsNullOrWhiteSpace))
                continue;

            if (RowValidator.TryParse(cells, map, out var customer, out var error))
            {
                customer.JobId = job.Id;
                customer.RowNumber = rowNumber;
                customer.CreatedBy = job.OwnerId;
                customers.Add(customer);
                success++;
            }
            else
            {
                var raw = string.Join(",", cells);
                errors.Add(new JobError { JobId = job.Id, RowNumber = rowNumber, Reason = error, RawLine = raw.Length > 1000 ? raw[..1000] : raw });
                failure++;
            }

            if (customers.Count + errors.Count < _opt.BatchSize)
                continue;

            var state = await SaveBatchAsync(job, workerId, customers, errors, rowNumber, success, failure, ct);
            if (state != JobStatus.Running)
                return state;

            customers.Clear();
            errors.Clear();
        }

        if (map is null)
            throw new InvalidFileException("File is empty.");

        if (rowNumber > job.CheckpointRow)
        {
            var state = await SaveBatchAsync(job, workerId, customers, errors, rowNumber, success, failure, ct);
            if (state != JobStatus.Running)
                return state;
        }

        return JobStatus.Completed;
    }

    private async Task<JobStatus?> SaveBatchAsync(Job job, string workerId, List<Customer> customers, List<JobError> errors,
        int lastRow, int success, int failure, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var conn = (NpgsqlConnection)db.Database.GetDbConnection();

        if (customers.Count > 0)
        {
            await using var copy = await conn.BeginBinaryImportAsync("""
                COPY "Customers" ("Id", "JobId", "RowNumber", "Name", "Email", "PhoneNumber", "City", "CreatedAt", "CreatedBy", "UpdatedAt")
                FROM STDIN (FORMAT BINARY)
                """, ct);
            foreach (var c in customers)
            {
                await copy.StartRowAsync(ct);
                await copy.WriteAsync(c.Id, NpgsqlDbType.Uuid, ct);
                await copy.WriteAsync(c.JobId, NpgsqlDbType.Uuid, ct);
                await copy.WriteAsync(c.RowNumber, NpgsqlDbType.Integer, ct);
                await copy.WriteAsync(c.Name, NpgsqlDbType.Text, ct);
                await copy.WriteAsync(c.Email, NpgsqlDbType.Text, ct);
                await copy.WriteAsync(c.PhoneNumber, NpgsqlDbType.Text, ct);
                await copy.WriteAsync(c.City, NpgsqlDbType.Text, ct);
                await copy.WriteAsync(c.CreatedAt, NpgsqlDbType.TimestampTz, ct);
                await copy.WriteAsync(c.CreatedBy, NpgsqlDbType.Uuid, ct);
                await copy.WriteAsync(c.CreatedAt, NpgsqlDbType.TimestampTz, ct);
            }
            await copy.CompleteAsync(ct);
        }

        if (errors.Count > 0)
        {
            db.JobErrors.AddRange(errors);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }

        var updated = await db.Jobs
            .Where(j => j.Id == job.Id && j.LockedBy == workerId && j.Status == JobStatus.Running)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.CheckpointRow, lastRow)
                .SetProperty(j => j.SuccessCount, success)
                .SetProperty(j => j.FailureCount, failure)
                .SetProperty(j => j.LockedUntil, j => DateTime.UtcNow.AddSeconds(_opt.LeaseSeconds))
                .SetProperty(j => j.UpdatedAt, DateTime.UtcNow), ct);

        if (updated == 0)
            return null;

        var cancelRequested = await db.Jobs.Where(j => j.Id == job.Id).Select(j => j.CancelRequested).FirstAsync(ct);
        await tx.CommitAsync(ct);
        return cancelRequested ? JobStatus.Cancelled : JobStatus.Running;
    }

    private async Task SetStatusAsync(Guid jobId, string workerId, JobStatus status, string? reason)
    {
        var finished = status != JobStatus.Queued;
        var updated = await db.Jobs
            .Where(j => j.Id == jobId && j.LockedBy == workerId && j.Status == JobStatus.Running)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, status)
                .SetProperty(j => j.FailureReason, reason)
                .SetProperty(j => j.CompletedAt, finished ? DateTime.UtcNow : (DateTime?)null)
                .SetProperty(j => j.LockedBy, (string?)null)
                .SetProperty(j => j.LockedUntil, (DateTime?)null)
                .SetProperty(j => j.UpdatedAt, DateTime.UtcNow));

        if (updated == 0)
            return;

        logger.LogInformation("Job {JobId} {Status} by {Worker}", jobId, status, workerId);

        var action = status switch
        {
            JobStatus.Completed => AuditAction.JobCompleted,
            JobStatus.Cancelled => AuditAction.JobCancelled,
            JobStatus.Failed => AuditAction.JobFailed,
            _ => (AuditAction?)null
        };
        if (action is not null)
            await AuditAsync(action.Value, jobId, reason is null ? workerId : $"{workerId}: {reason}");
    }

    private Task AuditAsync(AuditAction action, Guid jobId, string details)
    {
        db.AuditLogs.Add(new AuditLog { Action = action, ActorName = "system", JobId = jobId, Details = details });
        return db.SaveChangesAsync();
    }
}
