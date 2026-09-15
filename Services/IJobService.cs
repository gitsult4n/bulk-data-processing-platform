using BulkDataProcessingPlatform.Api.Dtos.Jobs;
using BulkDataProcessingPlatform.Api.Entities;

namespace BulkDataProcessingPlatform.Api.Services;

public record Caller(Guid UserId, string Username, bool IsAdmin, string? Ip);

public enum TransitionResult
{
    Done,
    Accepted,
    NotFound,
    Conflict
}

public interface IJobService
{
    Task<JobResponse> UploadAsync(IFormFile file, Caller caller, CancellationToken ct);
    Task<TransitionResult> StartAsync(Guid id, Caller caller, CancellationToken ct);
    Task<TransitionResult> CancelAsync(Guid id, Caller caller, CancellationToken ct);
    Task<TransitionResult> RetryAsync(Guid id, Caller caller, CancellationToken ct);
    Task<JobResponse?> GetAsync(Guid id, Caller caller, CancellationToken ct);
    Task<PagedResponse<JobResponse>> ListAsync(Caller caller, int page, int pageSize, CancellationToken ct);
    Task<bool> ExistsForAsync(Guid id, Caller caller, CancellationToken ct);
    Task RecordReportDownloadAsync(Guid id, Caller caller, CancellationToken ct);
    IAsyncEnumerable<JobError> StreamErrorsAsync(Guid id, CancellationToken ct);
}
