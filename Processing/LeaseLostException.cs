namespace BulkDataProcessingPlatform.Api.Processing;

// Another worker owns the job now (our lease expired). Stop silently; the new owner resumes from checkpoint.
public sealed class LeaseLostException(Guid jobId) : Exception($"Lease lost for job {jobId}");
