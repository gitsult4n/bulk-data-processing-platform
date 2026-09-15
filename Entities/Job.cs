using BulkDataProcessingPlatform.Api.Enums;

namespace BulkDataProcessingPlatform.Api.Entities;

public class Job : BaseEntity
{
    public Guid OwnerId { get; set; }
    public string OriginalFileName { get; set; } = string.Empty;
    public string BlobKey { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Uploaded;
    public int TotalRows { get; set; }
    public int CheckpointRow { get; set; }
    public int SuccessCount { get; set; }
    public int FailureCount { get; set; }
    public int Attempt { get; set; }
    public string? LockedBy { get; set; }
    public DateTime? LockedUntil { get; set; }
    public bool CancelRequested { get; set; }
    public string? FailureReason { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}
