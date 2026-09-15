using BulkDataProcessingPlatform.Api.Enums;

namespace BulkDataProcessingPlatform.Api.Dtos.Jobs;

public record JobResponse(
    Guid Id,
    string FileName,
    JobStatus Status,
    int Attempt,
    int TotalRows,
    int ProcessedRows,
    int SuccessCount,
    int FailureCount,
    int Percent,
    double RowsPerSecond,
    int? EtaSeconds,
    bool CancelRequested,
    string? FailureReason,
    DateTime CreatedAt,
    DateTime? StartedAt,
    DateTime? CompletedAt,
    Guid? OwnerId,
    string? OwnerUsername);
