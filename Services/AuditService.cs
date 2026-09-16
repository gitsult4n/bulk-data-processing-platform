using BulkDataProcessingPlatform.Api.Data;
using BulkDataProcessingPlatform.Api.Dtos.Audit;
using BulkDataProcessingPlatform.Api.Dtos.Jobs;
using BulkDataProcessingPlatform.Api.Entities;
using BulkDataProcessingPlatform.Api.Enums;
using Microsoft.EntityFrameworkCore;

namespace BulkDataProcessingPlatform.Api.Services;

public sealed class AuditService(AppDbContext db) : IAuditService
{
    public void Record(AuditAction action, Guid? actorId, string actorName, Guid? jobId, string? details = null, string? ip = null) =>
        db.AuditLogs.Add(new AuditLog
        {
            Action = action,
            ActorId = actorId,
            ActorName = actorName,
            JobId = jobId,
            Details = details,
            IpAddress = ip,
            At = DateTime.UtcNow
        });

    public async Task<PagedResponse<AuditLogResponse>> ListAsync(Guid? jobId, Guid? actorId, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = db.AuditLogs.AsNoTracking();
        if (jobId is not null) query = query.Where(a => a.JobId == jobId);
        if (actorId is not null) query = query.Where(a => a.ActorId == actorId);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(a => a.At)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AuditLogResponse(a.Id, a.At, a.ActorId, a.ActorName, a.Action, a.JobId, a.Details, a.IpAddress))
            .ToListAsync(ct);

        return new PagedResponse<AuditLogResponse>(items, page, pageSize, total);
    }
}
