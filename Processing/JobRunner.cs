using BulkDataProcessingPlatform.Api.Data;
using BulkDataProcessingPlatform.Api.Entities;
using BulkDataProcessingPlatform.Api.Enums;
using BulkDataProcessingPlatform.Api.Options;
using BulkDataProcessingPlatform.Api.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace BulkDataProcessingPlatform.Api.Processing;

public sealed class JobRunner(
    AppDbContext db,
    IBlobStorage blobs,
    IOptions<ProcessingOptions> options,
    ILogger<JobRunner> logger) : IJobRunner
{
    private readonly ProcessingOptions _opt = options.Value;

    public async Task RunAsync(Guid jobId, string workerId, CancellationToken ct)
    {
        var job = await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId, ct);
        var conn = (NpgsqlConnection)db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(ct);

        try
        {
            await AuditAsync(conn, job.Attempt > 1 ? AuditAction.JobReclaimed : AuditAction.JobClaimed, job.Id,
                $"{workerId} attempt {job.Attempt} from row {job.CheckpointRow}", ct);

            var cancelled = await ImportAsync(job, workerId, conn, ct);
            var status = cancelled ? JobStatus.Cancelled : JobStatus.Completed;

            await FinishAsync(conn, job.Id, workerId, status, null, CancellationToken.None);
            await AuditAsync(conn, cancelled ? AuditAction.JobCancelled : AuditAction.JobCompleted, job.Id, workerId, CancellationToken.None);
            logger.LogInformation("Job {JobId} {Status} by {Worker}", job.Id, status, workerId);
        }
        catch (LeaseLostException ex)
        {
            logger.LogWarning("{Message}", ex.Message);
        }
        catch (JobFailedException ex)
        {
            await FinishAsync(conn, job.Id, workerId, JobStatus.Failed, ex.Message, CancellationToken.None);
            await AuditAsync(conn, AuditAction.JobFailed, job.Id, $"{workerId}: {ex.Message}", CancellationToken.None);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // shutting down: hand the job back now instead of waiting for the lease to expire
            await ReleaseAsync(conn, job.Id, workerId, null, CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Job {JobId} attempt {Attempt} crashed", job.Id, job.Attempt);
            var reason = $"Attempt {job.Attempt}: {ex.Message}";

            if (job.Attempt >= _opt.MaxAttempts)
            {
                await FinishAsync(conn, job.Id, workerId, JobStatus.Failed, reason, CancellationToken.None);
                await AuditAsync(conn, AuditAction.JobFailed, job.Id, $"{workerId}: {ex.Message}", CancellationToken.None);
            }
            else
            {
                await ReleaseAsync(conn, job.Id, workerId, reason, CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    // Returns true when a cancel request was seen (job must end as Cancelled).
    private async Task<bool> ImportAsync(Job job, string workerId, NpgsqlConnection conn, CancellationToken ct)
    {
        Stream blob;
        try
        {
            blob = await blobs.OpenReadAsync(job.BlobKey, ct);
        }
        catch (FileNotFoundException)
        {
            throw new JobFailedException("Uploaded file not found in storage.");
        }

        await using (blob)
        using (var reader = new StreamReader(blob))
        {
            var header = await reader.ReadLineAsync(ct) ?? throw new JobFailedException("File is empty.");
            var map = RowValidator.ParseHeader(header);

            var valid = new List<ValidRow>(_opt.BatchSize);
            var errors = new List<ErrorRow>();
            var rowNumber = 0;
            var success = job.SuccessCount;
            var failure = job.FailureCount;

            while (await reader.ReadLineAsync(ct) is { } line)
            {
                rowNumber++;
                if (rowNumber <= job.CheckpointRow) continue;   // already committed by a previous attempt
                if (string.IsNullOrWhiteSpace(line)) continue;

                if (RowValidator.TryParse(rowNumber, line, map, out var validRow, out var errorRow))
                {
                    valid.Add(validRow);
                    success++;
                }
                else
                {
                    errors.Add(errorRow);
                    failure++;
                }

                if (valid.Count + errors.Count >= _opt.BatchSize)
                {
                    if (await CommitBatchAsync(job, workerId, conn, valid, errors, rowNumber, success, failure, ct))
                        return true;
                    valid.Clear();
                    errors.Clear();
                }
            }

            if (rowNumber > job.CheckpointRow)
                return await CommitBatchAsync(job, workerId, conn, valid, errors, rowNumber, success, failure, ct);

            return false;
        }
    }

    // One transaction: customer rows + error rows + checkpoint/counts + lease heartbeat. Returns CancelRequested.
    private async Task<bool> CommitBatchAsync(Job job, string workerId, NpgsqlConnection conn,
        List<ValidRow> valid, List<ErrorRow> errors, int lastRow, int success, int failure, CancellationToken ct)
    {
        await using var tx = await conn.BeginTransactionAsync(ct);
        var now = DateTime.UtcNow;

        if (valid.Count > 0)
        {
            await using var writer = await conn.BeginBinaryImportAsync(JobSql.CopyCustomers, ct);
            foreach (var row in valid)
            {
                await writer.StartRowAsync(ct);
                await writer.WriteAsync(Guid.NewGuid(), NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(job.Id, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(row.RowNumber, NpgsqlDbType.Integer, ct);
                await writer.WriteAsync(row.Name, NpgsqlDbType.Text, ct);
                await writer.WriteAsync(row.Email, NpgsqlDbType.Text, ct);
                await WriteNullableAsync(writer, row.Phone, ct);
                await WriteNullableAsync(writer, row.City, ct);
                await writer.WriteAsync(now, NpgsqlDbType.TimestampTz, ct);
                await writer.WriteAsync(job.OwnerId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(now, NpgsqlDbType.TimestampTz, ct);
            }
            await writer.CompleteAsync(ct);
        }

        if (errors.Count > 0)
        {
            await using var writer = await conn.BeginBinaryImportAsync(JobSql.CopyErrors, ct);
            foreach (var row in errors)
            {
                await writer.StartRowAsync(ct);
                await writer.WriteAsync(job.Id, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(row.RowNumber, NpgsqlDbType.Integer, ct);
                await writer.WriteAsync(row.Reason, NpgsqlDbType.Text, ct);
                await writer.WriteAsync(row.RawLine, NpgsqlDbType.Text, ct);
            }
            await writer.CompleteAsync(ct);
        }

        await using var cmd = new NpgsqlCommand(JobSql.Progress, conn, tx);
        cmd.Parameters.AddWithValue("row", lastRow);
        cmd.Parameters.AddWithValue("success", success);
        cmd.Parameters.AddWithValue("failure", failure);
        cmd.Parameters.AddWithValue("lease", (double)_opt.LeaseSeconds);
        cmd.Parameters.AddWithValue("job", job.Id);
        cmd.Parameters.AddWithValue("worker", workerId);

        var result = await cmd.ExecuteScalarAsync(ct);
        if (result is not bool cancelRequested)
            throw new LeaseLostException(job.Id);   // tx disposed without commit → rollback

        await tx.CommitAsync(ct);
        return cancelRequested;
    }

    private static Task WriteNullableAsync(NpgsqlBinaryImporter writer, string? value, CancellationToken ct) =>
        value is null ? writer.WriteNullAsync(ct) : writer.WriteAsync(value, NpgsqlDbType.Text, ct);

    private static Task FinishAsync(NpgsqlConnection conn, Guid jobId, string workerId, JobStatus status, string? reason, CancellationToken ct) =>
        ExecAsync(conn, JobSql.Finish, ct,
            ("job", jobId), ("worker", workerId), ("status", (int)status), ("reason", (object?)reason ?? DBNull.Value));

    private static Task ReleaseAsync(NpgsqlConnection conn, Guid jobId, string workerId, string? reason, CancellationToken ct) =>
        ExecAsync(conn, JobSql.Release, ct,
            ("job", jobId), ("worker", workerId), ("reason", (object?)reason ?? DBNull.Value));

    private static Task AuditAsync(NpgsqlConnection conn, AuditAction action, Guid jobId, string details, CancellationToken ct) =>
        ExecAsync(conn, JobSql.InsertAudit, ct,
            ("action", (int)action), ("job", jobId), ("details", details));

    private static async Task ExecAsync(NpgsqlConnection conn, string sql, CancellationToken ct, params (string Name, object Value)[] args)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (name, value) in args)
            cmd.Parameters.AddWithValue(name, value);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
