namespace BulkDataProcessingPlatform.Api.Processing;

public interface IJobRunner
{
    Task RunAsync(Guid jobId, string workerId, CancellationToken ct);
}
