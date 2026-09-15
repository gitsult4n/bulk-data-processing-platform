using BulkDataProcessingPlatform.Api.Enums;

namespace BulkDataProcessingPlatform.Api.Services;

public interface IAuditService
{
    void Record(AuditAction action, Guid? actorId, string actorName, Guid? jobId, string? details = null, string? ip = null);
}
