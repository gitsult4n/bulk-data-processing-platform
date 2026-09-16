using BulkDataProcessingPlatform.Api.Dtos.Audit;
using BulkDataProcessingPlatform.Api.Dtos.Jobs;
using BulkDataProcessingPlatform.Api.Enums;

namespace BulkDataProcessingPlatform.Api.Services;

public interface IAuditService
{
    void Record(AuditAction action, Guid? actorId, string actorName, Guid? jobId, string? details = null, string? ip = null);
    Task<PagedResponse<AuditLogResponse>> ListAsync(Guid? jobId, Guid? actorId, int page, int pageSize, CancellationToken ct);
}
