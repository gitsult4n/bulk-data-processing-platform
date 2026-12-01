using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using BulkDataProcessingPlatform.Api.Data;
using BulkDataProcessingPlatform.Api.Dtos.Jobs;
using BulkDataProcessingPlatform.Api.Entities;
using BulkDataProcessingPlatform.Api.Enums;
using BulkDataProcessingPlatform.Api.Processing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BulkDataProcessingPlatform.Api.Services;

public sealed class JobService(AppDbContext db, FileStorage storage, AuditService audit, IOptions<ProcessingOptions> options)
{
    public async Task<JobResponse> UploadAsync(IFormFile file, Caller caller, CancellationToken ct)
    {
        if (file.Length == 0)
            throw new InvalidFileException("File is empty.");
        if (file.Length > options.Value.MaxUploadBytes)
            throw new InvalidFileException("File too large.");
        if (!FileReader.IsSupported(file.FileName))
            throw new InvalidFileException($"Only {string.Join(", ", FileReader.Extensions)} files are accepted.");

        var totalRows = await CountRowsAsync(file, ct);
        var blobKey = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)) + Path.GetExtension(file.FileName).ToLowerInvariant();

        await using (var stream = file.OpenReadStream())
            await storage.SaveAsync(blobKey, stream, ct);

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
        audit.Record(AuditAction.FileUploaded, caller.UserId, caller.Username, job.Id,
            $"{job.OriginalFileName} ({file.Length} bytes, {totalRows} rows)", caller.Ip);
        await db.SaveChangesAsync(ct);

        return ToResponse(job, caller.IsAdmin ? caller.Username : null, caller.IsAdmin);
    }

    public async Task<TransitionResult> StartAsync(Guid id, Caller caller, CancellationToken ct)
    {
        if (!await ExistsAsync(id, caller, ct))
            return TransitionResult.NotFound;

        var affected = await db.Jobs
            .Where(j => j.Id == id && j.Status == JobStatus.Uploaded)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, JobStatus.Queued)
                .SetProperty(j => j.UpdatedAt, DateTime.UtcNow)
                .SetProperty(j => j.UpdatedBy, caller.UserId), ct);

        if (affected == 0)
            return TransitionResult.Conflict;

        audit.Record(AuditAction.JobStarted, caller.UserId, caller.Username, id, ip: caller.Ip);
        await db.SaveChangesAsync(ct);
        return TransitionResult.Accepted;
    }

    public async Task<TransitionResult> CancelAsync(Guid id, Caller caller, CancellationToken ct)
    {
        if (!await ExistsAsync(id, caller, ct))
            return TransitionResult.NotFound;

        var cancelledNow = await db.Jobs
            .Where(j => j.Id == id && j.Status == JobStatus.Queued)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, JobStatus.Cancelled)
                .SetProperty(j => j.CompletedAt, DateTime.UtcNow)
                .SetProperty(j => j.UpdatedAt, DateTime.UtcNow)
                .SetProperty(j => j.UpdatedBy, caller.UserId), ct);

        if (cancelledNow == 1)
        {
            audit.Record(AuditAction.JobCancelled, caller.UserId, caller.Username, id, "cancelled while queued", caller.Ip);
            await db.SaveChangesAsync(ct);
            return TransitionResult.Done;
        }

        var requested = await db.Jobs
            .Where(j => j.Id == id && j.Status == JobStatus.Running && !j.CancelRequested)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.CancelRequested, true)
                .SetProperty(j => j.UpdatedAt, DateTime.UtcNow)
                .SetProperty(j => j.UpdatedBy, caller.UserId), ct);

        if (requested == 0)
            return TransitionResult.Conflict;

        audit.Record(AuditAction.JobCancelRequested, caller.UserId, caller.Username, id, ip: caller.Ip);
        await db.SaveChangesAsync(ct);
        return TransitionResult.Accepted;
    }

    public async Task<TransitionResult> RetryAsync(Guid id, Caller caller, CancellationToken ct)
    {
        if (!await ExistsAsync(id, caller, ct))
            return TransitionResult.NotFound;

        var affected = await db.Jobs
            .Where(j => j.Id == id && (j.Status == JobStatus.Failed || j.Status == JobStatus.Cancelled))
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, JobStatus.Queued)
                .SetProperty(j => j.Attempt, 0)
                .SetProperty(j => j.CancelRequested, false)
                .SetProperty(j => j.FailureReason, (string?)null)
                .SetProperty(j => j.CompletedAt, (DateTime?)null)
                .SetProperty(j => j.UpdatedAt, DateTime.UtcNow)
                .SetProperty(j => j.UpdatedBy, caller.UserId), ct);

        if (affected == 0)
            return TransitionResult.Conflict;

        audit.Record(AuditAction.JobRetried, caller.UserId, caller.Username, id, "resume from checkpoint", caller.Ip);
        await db.SaveChangesAsync(ct);
        return TransitionResult.Accepted;
    }

    public async Task<JobResponse?> GetAsync(Guid id, Caller caller, CancellationToken ct)
    {
        var row = await Visible(caller)
            .Where(j => j.Id == id)
            .Select(j => new { Job = j, Owner = db.Users.Where(u => u.Id == j.OwnerId).Select(u => u.Username).FirstOrDefault() })
            .FirstOrDefaultAsync(ct);

        return row is null ? null : ToResponse(row.Job, row.Owner, caller.IsAdmin);
    }

    public async Task<PagedResponse<JobResponse>> ListAsync(Caller caller, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = Visible(caller);
        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(j => j.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(j => new { Job = j, Owner = db.Users.Where(u => u.Id == j.OwnerId).Select(u => u.Username).FirstOrDefault() })
            .ToListAsync(ct);

        return new PagedResponse<JobResponse>(rows.Select(r => ToResponse(r.Job, r.Owner, caller.IsAdmin)).ToList(), page, pageSize, total);
    }

    public Task<bool> ExistsAsync(Guid id, Caller caller, CancellationToken ct) =>
        Visible(caller).AnyAsync(j => j.Id == id, ct);

    public async Task WriteErrorReportAsync(Guid id, Caller caller, Stream output, CancellationToken ct)
    {
        audit.Record(AuditAction.ErrorReportDownloaded, caller.UserId, caller.Username, id, ip: caller.Ip);
        await db.SaveChangesAsync(ct);

        await using var writer = new StreamWriter(output);
        await writer.WriteLineAsync("row_number,reason,raw");
        var errors = db.JobErrors.AsNoTracking().Where(e => e.JobId == id).OrderBy(e => e.RowNumber).AsAsyncEnumerable();
        await foreach (var e in errors.WithCancellation(ct))
            await writer.WriteLineAsync($"{e.RowNumber},{Csv(e.Reason)},{Csv(e.RawLine)}");
    }

    private IQueryable<Job> Visible(Caller caller) =>
        caller.IsAdmin ? db.Jobs.AsNoTracking() : db.Jobs.AsNoTracking().Where(j => j.OwnerId == caller.UserId);

    private static async Task<int> CountRowsAsync(IFormFile file, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        var rows = 0;
        await foreach (var _ in FileReader.Rows(stream, file.FileName, ct))
            rows++;
        return Math.Max(0, rows - 1);
    }

    // Spreadsheet apps run cells starting with these as formulas; uploaded rows are untrusted.
    private static string Csv(string s)
    {
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0]))
            s = "'" + s;
        return s.IndexOfAny([',', '"', '\n', '\r']) < 0 ? s : $"\"{s.Replace("\"", "\"\"")}\"";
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
            j.Id, j.BlobKey, j.Status, j.Attempt, j.TotalRows, processed,
            j.SuccessCount, j.FailureCount, percent, Math.Round(rate, 1), eta, j.CancelRequested, j.FailureReason,
            j.CreatedAt, j.StartedAt, j.CompletedAt,
            includeOwner ? j.OwnerId : null, includeOwner ? ownerUsername : null);
    }
}

public record Caller(Guid UserId, string Username, bool IsAdmin, string? Ip)
{
    public static Caller From(HttpContext http) => new(
        Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!),
        http.User.FindFirstValue(ClaimTypes.Name) ?? "?",
        http.User.IsInRole(nameof(Role.Admin)),
        http.Connection.RemoteIpAddress?.ToString());
}
