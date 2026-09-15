using BulkDataProcessingPlatform.Api.Enums;

namespace BulkDataProcessingPlatform.Api.Dtos.Audit;

public record AuditLogResponse(
    long Id,
    DateTime At,
    Guid? ActorId,
    string ActorName,
    AuditAction Action,
    Guid? JobId,
    string? Details,
    string? IpAddress);
