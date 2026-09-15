namespace BulkDataProcessingPlatform.Api.Enums;

public enum AuditAction
{
    UserRegistered = 0,
    UserLoggedIn = 1,
    FileUploaded = 2,
    JobStarted = 3,
    JobCancelRequested = 4,
    JobCancelled = 5,
    JobRetried = 6,
    JobClaimed = 7,
    JobReclaimed = 8,
    JobCompleted = 9,
    JobFailed = 10,
    ErrorReportDownloaded = 11
}
