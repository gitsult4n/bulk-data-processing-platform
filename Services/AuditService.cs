using BulkDataProcessingPlatform.Api.Data;
using BulkDataProcessingPlatform.Api.Entities;
using BulkDataProcessingPlatform.Api.Enums;

namespace BulkDataProcessingPlatform.Api.Services;

// Adds to the caller's DbContext; the caller's SaveChanges commits the audit row together with the action.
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
}
