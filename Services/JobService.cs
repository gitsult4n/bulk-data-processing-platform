using System.Buffers.Text;
using System.Security.Cryptography;
using BulkDataProcessingPlatform.Api.Data;
using BulkDataProcessingPlatform.Api.Dtos.Jobs;
using BulkDataProcessingPlatform.Api.Entities;
using BulkDataProcessingPlatform.Api.Enums;
using BulkDataProcessingPlatform.Api.Processing;
using BulkDataProcessingPlatform.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace BulkDataProcessingPlatform.Api.Services;

public sealed class JobService(AppDbContext db, IBlobStorage blobStorage, IAuditService auditService) : IJobService
{
    public async Task<JobResponse> UploadAsync(IFormFile file, Caller caller, CancellationToken ct)
    {
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        var totalRows = await CountDataRowsAsync(file, extension, ct);
        var blobKey = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)) + extension;

        await using (var stream = file.OpenReadStream())
            await blobStorage.PutAsync(blobKey, stream, ct);

        var job = new Job
        {
            OwnerId = caller.UserId,
            CreatedBy = caller.UserId,
            OriginalFileName = Path.GetFileName(file.FileName),
            BlobKey = blobKey,
            FileSize = file.Length,
            TotalRows = totalRows
        };

        db.Jobs.Add(job);
        auditService.Record(AuditAction.FileUploaded, caller.UserId, caller.Username, job.Id,
            $"{job.OriginalFileName} ({file.Length} bytes, {totalRows} rows)", caller.Ip);
        await db.SaveChangesAsync(ct);

        return ToResponse(job, caller.IsAdmin ? caller.Username : null, caller.IsAdmin);
    }

    public async Task<TransitionResult> StartAsync(Guid id, Caller caller, CancellationToken ct)
    {
        if (!await ExistsForAsync(id, caller, ct))
            return TransitionResult.NotFound;

        var affected = await db.Jobs
            .Where(j => j.Id == id && j.Status == JobStatus.Uploaded)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, JobStatus.Queued)
                .SetProperty(j => j.UpdatedAt, DateTime.UtcNow)
                .SetProperty(j => j.UpdatedBy, (Guid?)caller.UserId), ct);

        if (affected == 0)
            return TransitionResult.Conflict;

        auditService.Record(AuditAction.JobStarted, caller.UserId, caller.Username, id, ip: caller.Ip);
        await db.SaveChangesAsync(ct);
        return TransitionResult.Accepted;
    }

    public async Task<TransitionResult> CancelAsync(Guid id, Caller caller, CancellationToken ct)
    {
        if (!await ExistsForAsync(id, caller, ct))
            return TransitionResult.NotFound;

        var cancelledNow = await db.Jobs
            .Where(j => j.Id == id && j.Status == JobStatus.Queued)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, JobStatus.Cancelled)
                .SetProperty(j => j.CompletedAt, DateTime.UtcNow)
                .SetProperty(j => j.UpdatedAt, DateTime.UtcNow)
                .SetProperty(j => j.UpdatedBy, (Guid?)caller.UserId), ct);

        if (cancelledNow == 1)
        {
            auditService.Record(AuditAction.JobCancelled, caller.UserId, caller.Username, id, "cancelled while queued", caller.Ip);
            await db.SaveChangesAsync(ct);
            return TransitionResult.Done;
        }

        var requested = await db.Jobs
            .Where(j => j.Id == id && j.Status == JobStatus.Running && !j.CancelRequested)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.CancelRequested, true)
                .SetProperty(j => j.UpdatedAt, DateTime.UtcNow)
                .SetProperty(j => j.UpdatedBy, (Guid?)caller.UserId), ct);

        if (requested == 1)
        {
            auditService.Record(AuditAction.JobCancelRequested, caller.UserId, caller.Username, id, ip: caller.Ip);
            await db.SaveChangesAsync(ct);
            return TransitionResult.Accepted;
        }

        return TransitionResult.Conflict;
    }

    public async Task<TransitionResult> RetryAsync(Guid id, Caller caller, CancellationToken ct)
    {
        if (!await ExistsForAsync(id, caller, ct))
            return TransitionResult.NotFound;

        var affected = await db.Jobs
            .Where(j => j.Id == id && (j.Status == JobStatus.Failed || j.Status == JobStatus.Cancelled))
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, JobStatus.Queued)
                .SetProperty(j => j.Attempt, 0)
                .SetProperty(j => j.CancelRequested, false)
                .SetProperty(j => j.FailureReason, (string?)null)
                .SetProperty(j => j.CompletedAt, (DateTime?)null)
                .SetProperty(j => j.LockedBy, (string?)null)
                .SetProperty(j => j.LockedUntil, (DateTime?)null)
                .SetProperty(j => j.UpdatedAt, DateTime.UtcNow)
                .SetProperty(j => j.UpdatedBy, (Guid?)caller.UserId), ct);

        if (affected == 0)
            return TransitionResult.Conflict;

        auditService.Record(AuditAction.JobRetried, caller.UserId, caller.Username, id, "resume from checkpoint", caller.Ip);
        await db.SaveChangesAsync(ct);
        return TransitionResult.Accepted;
    }

    public async Task<JobResponse?> GetAsync(Guid id, Caller caller, CancellationToken ct)
    {
        var row = await Visible(caller)
            .AsNoTracking()
            .Where(j => j.Id == id)
            .Select(j => new
            {
                Job = j,
                Owner = db.Users.Where(u => u.Id == j.OwnerId).Select(u => u.Username).FirstOrDefault()
            })
            .FirstOrDefaultAsync(ct);

        return row is null ? null : ToResponse(row.Job, row.Owner, caller.IsAdmin);
    }

    public async Task<PagedResponse<JobResponse>> ListAsync(Caller caller, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = Visible(caller).AsNoTracking();
        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(j => j.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(j => new
            {
                Job = j,
                Owner = db.Users.Where(u => u.Id == j.OwnerId).Select(u => u.Username).FirstOrDefault()
            })
            .ToListAsync(ct);

        return new PagedResponse<JobResponse>(
            rows.Select(r => ToResponse(r.Job, r.Owner, caller.IsAdmin)).ToList(), page, pageSize, total);
    }

    public Task<bool> ExistsForAsync(Guid id, Caller caller, CancellationToken ct) =>
        Visible(caller).AnyAsync(j => j.Id == id, ct);

    public Task RecordReportDownloadAsync(Guid id, Caller caller, CancellationToken ct)
    {
        auditService.Record(AuditAction.ErrorReportDownloaded, caller.UserId, caller.Username, id, ip: caller.Ip);
        return db.SaveChangesAsync(ct);
    }

    public IAsyncEnumerable<JobError> StreamErrorsAsync(Guid id, CancellationToken ct) =>
        db.JobErrors.AsNoTracking().Where(e => e.JobId == id).OrderBy(e => e.RowNumber).AsAsyncEnumerable();

    private IQueryable<Job> Visible(Caller caller) =>
        caller.IsAdmin ? db.Jobs : db.Jobs.Where(j => j.OwnerId == caller.UserId);

    private static async Task<int> CountDataRowsAsync(IFormFile file, string extension, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        using var reader = RowReaderFactory.Open(stream, extension);
        var rows = -1;
        while (await reader.ReadAsync(ct) is not null)
            rows++;
        return Math.Max(0, rows);
    }

    private static JobResponse ToResponse(Job j, string? ownerUsername, bool includeOwner)
    {
        var processed = j.CheckpointRow;
        var percent = j.TotalRows == 0
            ? (j.Status == JobStatus.Completed ? 100 : 0)
            : Math.Min(100, (int)((long)processed * 100 / j.TotalRows));

        var elapsed = j.StartedAt is null ? 0 : ((j.CompletedAt ?? DateTime.UtcNow) - j.StartedAt.Value).TotalSeconds;
        var rate = elapsed > 0 ? processed / elapsed : 0;
        int? eta = j.Status == JobStatus.Running && rate > 0 ? (int)((j.TotalRows - processed) / rate) : null;

        return new JobResponse(
            j.Id, j.OriginalFileName, j.Status, j.Attempt, j.TotalRows, processed,
            j.SuccessCount, j.FailureCount, percent, Math.Round(rate, 1), eta, j.CancelRequested, j.FailureReason,
            j.CreatedAt, j.StartedAt, j.CompletedAt,
            includeOwner ? j.OwnerId : null, includeOwner ? ownerUsername : null);
    }
}
