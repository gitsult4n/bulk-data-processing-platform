namespace BulkDataProcessingPlatform.Api.Processing;

public sealed class LeaseLostException(Guid jobId) : Exception($"Lease lost for job {jobId}");
